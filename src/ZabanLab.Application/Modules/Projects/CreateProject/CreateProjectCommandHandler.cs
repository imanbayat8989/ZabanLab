using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.CreateProject;

public sealed class CreateProjectCommandHandler : IRequestHandler<CreateProjectCommand, ProjectDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public CreateProjectCommandHandler(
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

    public async Task<ProjectDto> Handle(CreateProjectCommand request, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId is not { } ownerId)
        {
            throw new UnauthorizedException("An authenticated user is required to create a project.");
        }

        var project = ResearchProject.Create(
            request.Name,
            request.Description,
            ownerId,
            request.Objectives,
            request.Methodology);

        return await _workflow.ExecuteInTransactionAsync(
            async ct =>
            {
                if (await _projects.NameExistsForOwnerAsync(project.Name, ownerId, null, ct))
                {
                    throw new ConflictException($"The user already has a project named '{project.Name}'.");
                }

                await _projects.AddAsync(project, ct);

                await _members.AddAsync(
                    ProjectMember.Create(project.Id, ownerId, ProjectRole.Owner),
                    ct);

                await _activity.AddAsync(
                    ProjectActivity.Create(
                        project.Id,
                        ownerId,
                        ProjectActivityType.ProjectCreated,
                        $"Project '{project.Name}' was created.",
                        _clock.UtcNow),
                    ct);

                return project.ToDto();
            },
            cancellationToken);
    }
}
