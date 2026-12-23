using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.GetProjectById;

public sealed class GetProjectByIdQueryHandler : IRequestHandler<GetProjectByIdQuery, ProjectDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public GetProjectByIdQueryHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<ProjectDto> Handle(GetProjectByIdQuery request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId
            ?? throw new UnauthorizedException("An authenticated user is required.");

        var project = await _projects.GetByIdAsync(request.Id, cancellationToken);

        if (project is null)
        {
            throw new NotFoundException("Research project", request.Id);
        }

        var membership = await _members.GetAsync(project.Id, userId, cancellationToken);
        var role = ProjectAuthorization.ResolveRole(project, userId, membership);

        var canView = ProjectAccessRules.CanView(
            project,
            userId,
            _currentUser.IsInRole(RoleNames.Administrator),
            _currentUser.IsInRole(RoleNames.Reviewer),
            role);

        if (!canView)
        {
            throw new ForbiddenException("You are not allowed to read this project.");
        }

        return project.ToDto();
    }
}
