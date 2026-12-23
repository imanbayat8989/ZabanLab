using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Members.ChangeProjectMemberRole;

public sealed class ChangeProjectMemberRoleCommandHandler
    : IRequestHandler<ChangeProjectMemberRoleCommand, ProjectMemberDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectReviewRepository _reviews;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public ChangeProjectMemberRoleCommandHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectReviewRepository reviews,
        IProjectActivityRepository activity,
        IProjectWorkflowExecutor workflow,
        IUserAccountService accounts,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _projects = projects;
        _members = members;
        _reviews = reviews;
        _activity = activity;
        _workflow = workflow;
        _accounts = accounts;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<ProjectMemberDto> Handle(
        ChangeProjectMemberRoleCommand request,
        CancellationToken cancellationToken)
    {
        var callerId = ProjectAuthorization.RequireAuthenticatedUser(_currentUser);
        var role = ProjectRequestParsing.ParseAssignableRole(request.Role);

        return await _workflow.ExecuteWithProjectLockAsync(
            request.ProjectId,
            async ct =>
            {
                var project = await _projects.GetByIdAsync(request.ProjectId, ct)
                    ?? throw new NotFoundException("Research project", request.ProjectId);

                var callerMembership = await ProjectAuthorization.FindMembershipAsync(
                    _members, project.Id, callerId, ct);

                var callerRole = ProjectAuthorization.ResolveRole(project, callerId, callerMembership);

                ProjectAuthorization.RequirePermission(
                    project,
                    _currentUser,
                    callerId,
                    callerRole,
                    ProjectPermission.ManageMembers,
                    "Only the project owner or an administrator can manage members.");

                ProjectAuthorization.EnsureMembershipMutable(project);

                var member = await _members.GetAsync(project.Id, request.UserId, ct)
                    ?? throw new NotFoundException("Project member", request.UserId);

                if (member.Role == ProjectRole.Owner)
                {
                    throw new ConflictException("The project owner role cannot be changed.");
                }

                if (request.UserId == callerId && role == ProjectRole.Reviewer)
                {
                    throw new ForbiddenException("You cannot assign yourself as a reviewer.");
                }

                if (member.Role == role)
                {
                    var currentAccount = await _accounts.FindByIdAsync(member.UserId, ct);
                    return member.ToDto(currentAccount?.DisplayName, currentAccount?.Email);
                }

                var account = await _accounts.FindByIdAsync(request.UserId, ct)
                    ?? throw new NotFoundException("User account", request.UserId);

                ProjectAuthorization.ValidateAssignableRole(role, account);

                if (member.Role == ProjectRole.Reviewer &&
                    await _reviews.HasPendingForReviewerAsync(
                        project.Id, project.ReviewRound, member.UserId, ct))
                {
                    throw new ConflictException("A reviewer with a pending review cannot be removed or demoted.");
                }

                var previousRole = member.Role;
                member.ChangeRole(role);

                await _members.UpdateAsync(member, ct);

                var label = account.DisplayName ?? account.Email ?? member.UserId.ToString();
                await _activity.AddAsync(
                    ProjectActivity.Create(
                        project.Id,
                        callerId,
                        ProjectActivityType.MemberRoleChanged,
                        $"User {label} changed from {previousRole} to {role}.",
                        _clock.UtcNow),
                    ct);

                return member.ToDto(account.DisplayName, account.Email);
            },
            cancellationToken);
    }
}
