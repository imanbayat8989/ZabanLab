using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Projects.Activity.GetProjectActivity;

public sealed class GetProjectActivityQueryHandler
    : IRequestHandler<GetProjectActivityQuery, PagedResult<ProjectActivityDto>>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectActivityRepository _activity;
    private readonly ICurrentUser _currentUser;

    public GetProjectActivityQueryHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectActivityRepository activity,
        ICurrentUser currentUser)
    {
        _projects = projects;
        _members = members;
        _activity = activity;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<ProjectActivityDto>> Handle(
        GetProjectActivityQuery request,
        CancellationToken cancellationToken)
    {
        var callerId = ProjectAuthorization.RequireAuthenticatedUser(_currentUser);
        var isAdministrator = ProjectAuthorization.IsAdministrator(_currentUser);

        if (request.IncludeDeleted && !isAdministrator)
        {
            throw new ForbiddenException("Only an administrator can read deleted project history.");
        }

        var project = isAdministrator && request.IncludeDeleted
            ? await _projects.GetByIdIncludingDeletedAsync(request.ProjectId, cancellationToken)
            : await _projects.GetByIdAsync(request.ProjectId, cancellationToken);

        if (project is null)
        {
            throw new NotFoundException("Research project", request.ProjectId);
        }

        var membership = await ProjectAuthorization.FindMembershipAsync(
            _members, project.Id, callerId, cancellationToken);

        var role = ProjectAuthorization.ResolveRole(project, callerId, membership);

        ProjectAuthorization.RequirePermission(
            project,
            _currentUser,
            callerId,
            role,
            ProjectPermission.ViewActivity,
            "You are not allowed to read the activity of this project.");

        var (items, totalCount) = await _activity.ListAsync(
            project.Id,
            request.Page,
            request.PageSize,
            cancellationToken);

        return new PagedResult<ProjectActivityDto>(
            items.Select(activity => activity.ToDto()).ToArray(),
            request.Page,
            request.PageSize,
            totalCount);
    }
}
