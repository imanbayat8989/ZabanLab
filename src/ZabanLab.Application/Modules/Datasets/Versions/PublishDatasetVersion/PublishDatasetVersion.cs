using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Versions.PublishDatasetVersion;

public sealed record PublishDatasetVersionCommand(
    Guid ProjectId,
    Guid DatasetId,
    int VersionNumber) : ICommand<DatasetVersionDto>;

public sealed class PublishDatasetVersionCommandValidator : AbstractValidator<PublishDatasetVersionCommand>
{
    public PublishDatasetVersionCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(command => command.VersionNumber)
            .GreaterThanOrEqualTo(1).WithMessage("The version number must be at least 1.");
    }
}

public sealed class PublishDatasetVersionCommandHandler
    : IRequestHandler<PublishDatasetVersionCommand, DatasetVersionDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetValidationRepository _validation;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public PublishDatasetVersionCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetValidationRepository validation,
        IDatasetActivityRepository activity,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _datasets = datasets;
        _versions = versions;
        _validation = validation;
        _activity = activity;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<DatasetVersionDto> Handle(
        PublishDatasetVersionCommand request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        return await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var (project, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
                    request.ProjectId,
                    request.DatasetId,
                    includeDeleted: false,
                    DatasetOperation.PublishVersion,
                    "Only the dataset owner or an administrator can publish a dataset version.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                var version = await DatasetAuthorization.RequireVersionAsync(
                    _versions, dataset.Id, request.VersionNumber, ct);

                DatasetAuthorization.EnsureProjectWritable(project);
                DatasetAuthorization.EnsureDatasetContentWritable(dataset);
                DatasetAuthorization.EnsureVersionDraft(version);

                var latestRun = await _validation.GetLatestAsync(version.Id, ct);

                if (latestRun is null)
                {
                    throw new ConflictException("The version has no validation run.");
                }

                if (latestRun.Status != ValidationRunStatus.Passed || latestRun.ErrorCount != 0)
                {
                    throw new ConflictException(
                        "The latest validation run must pass with zero errors before publishing.");
                }

                if (latestRun.ContentRevision != version.ContentRevision)
                {
                    throw new ConflictException(
                        "The latest validation run is stale because the version content changed.");
                }

                var statistics = await _versions.GetStatisticsAsync(version.Id, ct);

                if (statistics.DocumentCount == 0)
                {
                    throw new ConflictException(
                        "A version must contain at least one document before publishing.");
                }

                var now = _clock.UtcNow;
                var previousDatasetStatus = dataset.Status;

                version.MarkPublished(now, caller.UserId);

                var datasetChanged = dataset.Status == DatasetStatus.Draft;
                if (datasetChanged)
                {
                    dataset.MarkActive();
                }

                await _versions.UpdateAsync(version, ct);

                if (datasetChanged)
                {
                    await _datasets.UpdateAsync(dataset, ct);
                }

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.VersionPublished,
                        $"Version {version.VersionNumber} was published for dataset '{dataset.Name}'.",
                        now),
                    ct);

                if (datasetChanged)
                {
                    await _activity.AddAsync(
                        DatasetActivity.Create(
                            dataset.Id,
                            caller.UserId,
                            DatasetActivityType.DatasetStatusChanged,
                            $"Dataset '{dataset.Name}' status changed from {previousDatasetStatus} to {dataset.Status}.",
                            now),
                        ct);
                }

                return version.ToDto(statistics);
            },
            cancellationToken);
    }
}
