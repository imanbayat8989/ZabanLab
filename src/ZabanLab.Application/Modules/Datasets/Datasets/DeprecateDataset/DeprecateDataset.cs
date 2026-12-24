using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Datasets.DeprecateDataset;

public sealed record DeprecateDatasetCommand(
    Guid ProjectId,
    Guid DatasetId) : ICommand<DatasetDto>;

public sealed class DeprecateDatasetCommandValidator : AbstractValidator<DeprecateDatasetCommand>
{
    public DeprecateDatasetCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");
    }
}

public sealed class DeprecateDatasetCommandHandler : IRequestHandler<DeprecateDatasetCommand, DatasetDto>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public DeprecateDatasetCommandHandler(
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

    public async Task<DatasetDto> Handle(DeprecateDatasetCommand request, CancellationToken cancellationToken)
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
                    DatasetOperation.DeprecateDataset,
                    "Only the dataset owner or an administrator can deprecate a dataset.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                DatasetAuthorization.EnsureProjectWritable(project);

                if (dataset.Status == DatasetStatus.Active &&
                    await _versions.HasDraftAsync(dataset.Id, ct))
                {
                    throw new ConflictException(
                        "A dataset with a draft version cannot be deprecated.");
                }

                var previousStatus = dataset.Status;
                dataset.Deprecate();

                await _datasets.UpdateAsync(dataset, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.DatasetStatusChanged,
                        $"Dataset '{dataset.Name}' status changed from {previousStatus} to {dataset.Status}.",
                        _clock.UtcNow),
                    ct);

                var numbers = await _versions.GetVersionNumbersAsync(dataset.Id, ct);

                return dataset.ToDto(numbers.DraftVersionNumber, numbers.LatestPublishedVersionNumber);
            },
            cancellationToken);
    }
}
