using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Members.ListProjectMembers;

public sealed class ListProjectMembersQueryHandler
    : IRequestHandler<ListProjectMembersQuery, IReadOnlyList<ProjectMemberDto>>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;

    public ListProjectMembersQueryHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IUserAccountService accounts,
        ICurrentUser currentUser)
    {
        _projects = projects;
        _members = members;
        _accounts = accounts;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<ProjectMemberDto>> Handle(
        ListProjectMembersQuery request,
        CancellationToken cancellationToken)
    {
        var callerId = ProjectAuthorization.RequireAuthenticatedUser(_currentUser);

        var project = await _projects.GetByIdAsync(request.ProjectId, cancellationToken)
            ?? throw new NotFoundException("Research project", request.ProjectId);

        var callerMembership = await ProjectAuthorization.FindMembershipAsync(
            _members, project.Id, callerId, cancellationToken);

        var callerRole = ProjectAuthorization.ResolveRole(project, callerId, callerMembership);

        ProjectAuthorization.RequirePermission(
            project,
            _currentUser,
            callerId,
            callerRole,
            ProjectPermission.ViewMembers,
            "You are not allowed to read the members of this project.");

        var members = await _members.ListByProjectAsync(project.Id, cancellationToken);
        var result = new List<ProjectMemberDto>(members.Count);

        foreach (var member in members
                     .OrderBy(member => member.Role == ProjectRole.Owner ? 0 : 1)
                     .ThenBy(member => member.CreatedAtUtc)
                     .ThenBy(member => member.UserId))
        {
            var account = await _accounts.FindByIdAsync(member.UserId, cancellationToken);
            result.Add(member.ToDto(account?.DisplayName, account?.Email));
        }

        return result;
    }
}
