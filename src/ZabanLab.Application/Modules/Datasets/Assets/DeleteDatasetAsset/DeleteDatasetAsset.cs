using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Assets.DeleteDatasetAsset;

public sealed record DeleteDatasetAssetCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    Guid AssetId) : ICommand<Unit>;

public sealed class DeleteDatasetAssetCommandValidator : AbstractValidator<DeleteDatasetAssetCommand>
{
    public DeleteDatasetAssetCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(command => command.AssetId)
            .NotEmpty().WithMessage("An asset identifier is required.");
    }
}

public sealed class DeleteDatasetAssetCommandHandler
    : IRequestHandler<DeleteDatasetAssetCommand, Unit>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetAssetRepository _assets;
    private readonly IDatasetActivityRepository _activity;
    private readonly IFileStorage _storage;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public DeleteDatasetAssetCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetAssetRepository assets,
        IDatasetActivityRepository activity,
        IFileStorage storage,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _datasets = datasets;
        _versions = versions;
        _assets = assets;
        _activity = activity;
        _storage = storage;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Unit> Handle(DeleteDatasetAssetCommand request, CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var storageKey = await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var (project, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
                    request.ProjectId,
                    request.DatasetId,
                    includeDeleted: false,
                    DatasetOperation.RemoveAsset,
                    "You are not allowed to remove assets from this dataset version.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                var version = await DatasetAuthorization.RequireVersionAsync(
                    _versions, dataset.Id, request.VersionNumber, ct);

                var asset = await _assets.GetByIdAsync(version.Id, request.AssetId, ct)
                    ?? throw new NotFoundException("Dataset asset", request.AssetId);

                DatasetAuthorization.EnsureProjectWritable(project);
                DatasetAuthorization.EnsureDatasetContentWritable(dataset);
                DatasetAuthorization.EnsureVersionDraft(version);

                await _assets.RemoveAsync(asset, ct);

                version.RegisterContentChange();
                await _versions.UpdateAsync(version, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.AssetRemoved,
                        $"An asset was removed from version {version.VersionNumber} of dataset '{dataset.Name}'.",
                        _clock.UtcNow),
                    ct);

                return asset.StorageKey;
            },
            cancellationToken);

        try
        {
            await _storage.DeleteAsync(storageKey, CancellationToken.None);
        }
        catch
        {
            // Delete happens after commit; a failure leaves an orphan for cleanup.
        }

        return Unit.Value;
    }
}
