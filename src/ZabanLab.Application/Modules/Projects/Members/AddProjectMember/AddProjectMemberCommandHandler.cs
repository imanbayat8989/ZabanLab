using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Members.AddProjectMember;

public sealed class AddProjectMemberCommandHandler
    : IRequestHandler<AddProjectMemberCommand, ProjectMemberDto>
{
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly IProjectActivityRepository _activity;
    private readonly IProjectWorkflowExecutor _workflow;
    private readonly IUserAccountService _accounts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public AddProjectMemberCommandHandler(
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        IProjectActivityRepository activity,
        IProjectWorkflowExecutor workflow,
        IUserAccountService accounts,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _projects = projects;
        _members = members;
        _activity = activity;
        _workflow = workflow;
        _accounts = accounts;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<ProjectMemberDto> Handle(
        AddProjectMemberCommand request,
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

                if (request.UserId == callerId && role == ProjectRole.Reviewer)
                {
                    throw new ForbiddenException("You cannot assign yourself as a reviewer.");
                }

                var account = await _accounts.FindByIdAsync(request.UserId, ct)
                    ?? throw new NotFoundException("User account", request.UserId);

                ProjectAuthorization.ValidateAssignableRole(role, account);

                var existing = await _members.GetAsync(project.Id, request.UserId, ct);

                if (existing is not null)
                {
                    throw new ConflictException("The user is already a member of this project.");
                }

                var member = ProjectMember.Create(project.Id, request.UserId, role);

                await _members.AddAsync(member, ct);

                var label = account.DisplayName ?? account.Email ?? request.UserId.ToString();
                await _activity.AddAsync(
                    ProjectActivity.Create(
                        project.Id,
                        callerId,
                        ProjectActivityType.MemberAdded,
                        $"User {label} was added as {role}.",
                        _clock.UtcNow),
                    ct);

                return member.ToDto(account.DisplayName, account.Email);
            },
            cancellationToken);
    }
}
