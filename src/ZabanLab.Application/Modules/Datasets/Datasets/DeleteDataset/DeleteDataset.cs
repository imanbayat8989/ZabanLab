using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Datasets.DeleteDataset;

public sealed record DeleteDatasetCommand(
    Guid ProjectId,
    Guid DatasetId) : ICommand<Unit>;

public sealed class DeleteDatasetCommandValidator : AbstractValidator<DeleteDatasetCommand>
{
    public DeleteDatasetCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");
    }
}

public sealed class DeleteDatasetCommandHandler : IRequestHandler<DeleteDatasetCommand, Unit>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetActivityRepository _activity;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public DeleteDatasetCommandHandler(
        IDatasetRepository datasets,
        IDatasetActivityRepository activity,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _datasets = datasets;
        _activity = activity;
        _projects = projects;
        _members = members;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Unit> Handle(DeleteDatasetCommand request, CancellationToken cancellationToken)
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
                    DatasetOperation.DeleteDataset,
                    "Only the dataset owner or an administrator can delete a dataset.",
                    _projects,
                    _datasets,
                    _members,
                    _currentUser,
                    userId,
                    ct);

                DatasetAuthorization.EnsureProjectWritable(project);

                var now = _clock.UtcNow;
                dataset.MarkDeleted(now, caller.UserId);

                await _datasets.UpdateAsync(dataset, ct);

                await _activity.AddAsync(
                    DatasetActivity.Create(
                        dataset.Id,
                        caller.UserId,
                        DatasetActivityType.DatasetDeleted,
                        $"Dataset '{dataset.Name}' was deleted.",
                        now),
                    ct);

                return Unit.Value;
            },
            cancellationToken);
    }
}
