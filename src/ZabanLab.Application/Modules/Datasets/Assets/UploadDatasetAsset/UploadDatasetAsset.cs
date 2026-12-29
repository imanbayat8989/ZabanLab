using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Assets.UploadDatasetAsset;

public sealed record UploadDatasetAssetCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber,
    DatasetAssetType AssetType,
    string FileName,
    Stream Content) : ICommand<DatasetAssetDto>;

public sealed class UploadDatasetAssetCommandValidator : AbstractValidator<UploadDatasetAssetCommand>
{
    public UploadDatasetAssetCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");

        RuleFor(command => command.AssetType)
            .IsInEnum().WithMessage("Unknown dataset asset type.");

        RuleFor(command => command.FileName)
            .NotEmpty().WithMessage("A file name is required.");

        RuleFor(command => command.Content)
            .NotNull().WithMessage("A file is required.");
    }
}

public sealed class UploadDatasetAssetCommandHandler
    : IRequestHandler<UploadDatasetAssetCommand, DatasetAssetDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetAssetRepository _assets;
    private readonly IDatasetActivityRepository _activity;
    private readonly IFileStorage _storage;
    private readonly DatasetAssetUploadOptions _options;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public UploadDatasetAssetCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetAssetRepository assets,
        IDatasetActivityRepository activity,
        IFileStorage storage,
        DatasetAssetUploadOptions options,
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
        _options = options;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<DatasetAssetDto> Handle(
        UploadDatasetAssetCommand request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        // Pre-check before reading a large stream. The lock re-checks everything below.
        var (project, dataset, _) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            includeDeleted: false,
            DatasetOperation.UploadAsset,
            "You are not allowed to upload assets to this dataset version.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var precheckedVersion = await DatasetAuthorization.RequireVersionAsync(
            _versions, dataset.Id, request.VersionNumber, cancellationToken);

        DatasetAuthorization.EnsureProjectWritable(project);
        DatasetAuthorization.EnsureDatasetContentWritable(dataset);
        DatasetAuthorization.EnsureVersionDraft(precheckedVersion);

        var inspected = await DatasetAssetFileInspector.InspectAsync(
            request.AssetType,
            request.FileName,
            request.Content,
            _options,
            cancellationToken);

        var saved = await _storage.SaveAsync(
            request.Content,
            new FileStorageWriteOptions(
                inspected.Extension,
                inspected.ContentType,
                _options.MaxFileSizeBytes),
            cancellationToken);

        try
        {
            return await _workflow.ExecuteWithProjectLockAsync(
                request.ProjectId,
                async ct =>
                {
                    var (lockedProject, lockedDataset, lockedCaller) =
                        await DatasetAuthorization.LoadDatasetAsync(
                            request.ProjectId,
                            request.DatasetId,
                            includeDeleted: false,
                            DatasetOperation.UploadAsset,
                            "You are not allowed to upload assets to this dataset version.",
                            _projects,
                            _datasets,
                            _members,
                            _currentUser,
                            userId,
                            ct);

                    var lockedVersion = await DatasetAuthorization.RequireVersionAsync(
                        _versions, lockedDataset.Id, request.VersionNumber, ct);

                    DatasetAuthorization.EnsureProjectWritable(lockedProject);
                    DatasetAuthorization.EnsureDatasetContentWritable(lockedDataset);
                    DatasetAuthorization.EnsureVersionDraft(lockedVersion);

                    var asset = DatasetAsset.Create(
                        lockedVersion.Id,
                        request.AssetType,
                        inspected.FileName,
                        inspected.ContentType,
                        saved.SizeBytes,
                        saved.Sha256Hash,
                        saved.ProviderName,
                        saved.StorageKey);

                    await _assets.AddAsync(asset, ct);

                    lockedVersion.RegisterContentChange();
                    await _versions.UpdateAsync(lockedVersion, ct);

                    await _activity.AddAsync(
                        DatasetActivity.Create(
                            lockedDataset.Id,
                            lockedCaller.UserId,
                            DatasetActivityType.AssetUploaded,
                            $"An asset was uploaded to version {lockedVersion.VersionNumber} of dataset '{lockedDataset.Name}'.",
                            _clock.UtcNow),
                        ct);

                    return asset.ToDto();
                },
                cancellationToken);
        }
        catch
        {
            try
            {
                await _storage.DeleteAsync(saved.StorageKey, CancellationToken.None);
            }
            catch
            {
                // Best-effort compensation. The orphan scanner removes failed deletes later.
            }

            throw;
        }
    }
}
