using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Datasets.ArchiveDataset;

public sealed record ArchiveDatasetCommand(
    Guid ProjectId,
    Guid DatasetId) : ICommand<DatasetDto>;

public sealed class ArchiveDatasetCommandValidator : AbstractValidator<ArchiveDatasetCommand>
{
    public ArchiveDatasetCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");
    }
}

public sealed class ArchiveDatasetCommandHandler : IRequestHandler<ArchiveDatasetCommand, DatasetDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public ArchiveDatasetCommandHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IDatasetActivityRepository activity,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _datasets = datasets;
        _versions = versions;
        _activity = activity;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<DatasetDto> Handle(ArchiveDatasetCommand request, CancellationToken cancellationToken)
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
                    DatasetOperation.ArchiveDataset,
                    "Only the dataset owner or an administrator can archive a dataset.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                DatasetAuthorization.EnsureProjectWritable(project);

                if (dataset.Status == DatasetStatus.Archived)
                {
                    throw new ConflictException("The dataset is already archived and cannot be reopened.");
                }

                var now = _clock.UtcNow;
                var previousStatus = dataset.Status;
                var draft = await _versions.GetDraftAsync(dataset.Id, ct);

                dataset.Archive();

                if (draft is not null)
                {
                    draft.MarkDiscarded(now);
                    await _versions.UpdateAsync(draft, ct);
                }

                await _datasets.UpdateAsync(dataset, ct);

                if (draft is not null)
                {
                    await _activity.AddAsync(
                        DatasetActivity.Create(
                            dataset.Id,
                            caller.UserId,
                            DatasetActivityType.VersionDiscarded,
                            $"Version {draft.VersionNumber} was discarded when dataset '{dataset.Name}' was archived.",
                            now),
                        ct);
                }

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.DatasetStatusChanged,
                        $"Dataset '{dataset.Name}' status changed from {previousStatus} to {dataset.Status}.",
                        now),
                    ct);

                var numbers = await _versions.GetVersionNumbersAsync(dataset.Id, ct);

                return dataset.ToDto(numbers.DraftVersionNumber, numbers.LatestPublishedVersionNumber);
            },
            cancellationToken);
    }
}
