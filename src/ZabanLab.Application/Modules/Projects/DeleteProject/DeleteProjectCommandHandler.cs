using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.DeleteProject;

public sealed class DeleteProjectCommandHandler : IRequestHandler<DeleteProjectCommand, Unit>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public DeleteProjectCommandHandler(
        IResearchProjectRepository projects,
        IProjectActivityRepository activity,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _projects = projects;
        _activity = activity;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Unit> Handle(DeleteProjectCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId
            ?? throw new UnauthorizedException("An authenticated user is required.");

        return await _workflow.ExecuteWithProjectLockAsync(
            request.Id,
            async ct =>
            {
                var project = await _projects.GetByIdAsync(request.Id, ct)
                    ?? throw new NotFoundException("Research project", request.Id);

                var isAdministrator = _currentUser.IsInRole(RoleNames.Administrator);

                if (!ProjectAccessRules.CanDelete(project, userId, isAdministrator))
                {
                    throw new ForbiddenException("You are not allowed to delete this project.");
                }

                project.MarkDeleted(_clock.UtcNow, userId);

                await _projects.UpdateAsync(project, ct);

                await _activity.AddAsync(
                    ProjectActivity.Create(
                        project.Id,
                        userId,
                        ProjectActivityType.ProjectDeleted,
                        $"Project '{project.Name}' was deleted.",
                        _clock.UtcNow),
                    ct);

                return Unit.Value;
            },
            cancellationToken);
    }
}
