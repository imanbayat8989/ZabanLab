using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.UpdateProject;

public sealed class UpdateProjectCommandHandler : IRequestHandler<UpdateProjectCommand, ProjectDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public UpdateProjectCommandHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectActivityRepository activity,
        IProjectWorkflowExecutor workflow,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _projects = projects;
        _members = members;
        _activity = activity;
        _workflow = workflow;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<ProjectDto> Handle(UpdateProjectCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId
            ?? throw new UnauthorizedException("An authenticated user is required.");

        ProjectStatus? targetStatus = null;

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!Enum.TryParse<ProjectStatus>(request.Status, true, out var parsed) ||
                !Enum.IsDefined(parsed) ||
                parsed is ProjectStatus.UnderReview or ProjectStatus.ChangesRequested or ProjectStatus.Approved)
            {
                throw new RequestValidationException(new Dictionary<string, string[]>
                {
                    ["Status"] = ["The status must be one of: Draft, Active, Archived."]
                });
            }

            targetStatus = parsed;
        }

        return await _workflow.ExecuteWithProjectLockAsync(
            request.Id,
            async ct =>
            {
                var project = await _projects.GetByIdAsync(request.Id, ct)
                    ?? throw new NotFoundException("Research project", request.Id);

                var membership = await ProjectAuthorization.FindMembershipAsync(
                    _members, project.Id, userId, ct);

                var role = ProjectAuthorization.ResolveRole(project, userId, membership);

                ProjectAuthorization.RequirePermission(
                    project,
                    _currentUser,
                    userId,
                    role,
                    ProjectPermission.EditContent,
                    "You are not allowed to change this project.");

                if (targetStatus is not null && targetStatus != project.Status)
                {
                    ProjectAuthorization.RequirePermission(
                        project,
                        _currentUser,
                        userId,
                        role,
                        ProjectPermission.ManageLifecycle,
                        "Only the project owner or an administrator can change the project status.");
                }

                var previousStatus = project.Status;
                var previousName = project.Name;
                var previousDescription = project.Description;
                var previousObjectives = project.Objectives;
                var previousMethodology = project.Methodology;

                project.UpdateDetails(
                    request.Name,
                    request.Description,
                    request.Objectives,
                    request.Methodology);

                if (targetStatus is { } status)
                {
                    project.ChangeStatus(status);
                }

                if (await _projects.NameExistsForOwnerAsync(
                        project.Name,
                        project.OwnerId,
                        project.Id,
                        ct))
                {
                    throw new ConflictException($"The owner already has a project named '{project.Name}'.");
                }

                await _projects.UpdateAsync(project, ct);

                var contentChanged =
                    !string.Equals(previousName, project.Name, StringComparison.Ordinal) ||
                    !string.Equals(previousDescription, project.Description, StringComparison.Ordinal) ||
                    !string.Equals(previousObjectives, project.Objectives, StringComparison.Ordinal) ||
                    !string.Equals(previousMethodology, project.Methodology, StringComparison.Ordinal);

                if (contentChanged)
                {
                    await _activity.AddAsync(
                        ProjectActivity.Create(
                            project.Id,
                            userId,
                            ProjectActivityType.ProjectUpdated,
                            "Project content was updated.",
                            _clock.UtcNow),
                        ct);
                }

                if (previousStatus != project.Status)
                {
                    await _activity.AddAsync(
                        ProjectActivity.Create(
                            project.Id,
                            userId,
                            ProjectActivityType.StatusChanged,
                            $"Project status changed from {previousStatus} to {project.Status}.",
                            _clock.UtcNow),
                        ct);
                }

                return project.ToDto();
            },
            cancellationToken);
    }
}
