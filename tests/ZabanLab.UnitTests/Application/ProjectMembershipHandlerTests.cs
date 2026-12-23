using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.Members.AddProjectMember;
using ZabanLab.Application.Modules.Projects.Members.ChangeProjectMemberRole;
using ZabanLab.Application.Modules.Projects.Members.ListProjectMembers;
using ZabanLab.Application.Modules.Projects.Members.RemoveProjectMember;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class ProjectMembershipHandlerTests
{
    private readonly InMemoryResearchProjectRepository _projects = new();
    private readonly InMemoryProjectMemberRepository _members = new();
    private readonly InMemoryProjectReviewRepository _reviews = new();
    private readonly InMemoryProjectActivityRepository _activities = new();
    private readonly InMemoryProjectWorkflowExecutor _workflow = new();
    private readonly FakeUserAccountService _accounts = new();
    private readonly FixedClock _clock = FixedClock.Default;
    private readonly Guid _ownerId = Guid.CreateVersion7();
    private readonly Guid _researcherId = Guid.CreateVersion7();
    private readonly Guid _reviewerId = Guid.CreateVersion7();
    private readonly Guid _adminId = Guid.CreateVersion7();
    private readonly ResearchProject _project;

    public ProjectMembershipHandlerTests()
    {
        _project = ResearchProject.Create("Collaboration study", null, _ownerId);
        _project.Activate();
        _projects.AddAsync(_project).GetAwaiter().GetResult();

        _members.AddAsync(ProjectMember.Create(_project.Id, _ownerId, ProjectRole.Owner))
            .GetAwaiter().GetResult();

        _accounts.Accounts.Add(new UserAccount(
            _ownerId, "owner@example.org", "owner@example.org", "Owner", true,
            [RoleNames.Researcher], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _researcherId, "researcher@example.org", "researcher@example.org", "Researcher", true,
            [RoleNames.Researcher], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _reviewerId, "reviewer@example.org", "reviewer@example.org", "Reviewer", true,
            [RoleNames.Reviewer], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _adminId, "admin@example.org", "admin@example.org", "Admin", true,
            [RoleNames.Administrator], _clock.UtcNow));
    }

    private static FakeCurrentUser User(Guid id, params string[] roles) =>
        new() { UserId = id, Roles = new HashSet<string>(roles, StringComparer.Ordinal) };

    private AddProjectMemberCommandHandler AddHandler(FakeCurrentUser user) =>
        new(_projects, _members, _activities, _workflow, _accounts, user, _clock);

    private ChangeProjectMemberRoleCommandHandler ChangeHandler(FakeCurrentUser user) =>
        new(_projects, _members, _reviews, _activities, _workflow, _accounts, user, _clock);

    private RemoveProjectMemberCommandHandler RemoveHandler(FakeCurrentUser user) =>
        new(_projects, _members, _reviews, _activities, _workflow, _accounts, user, _clock);

    private ListProjectMembersQueryHandler ListHandler(FakeCurrentUser user) =>
        new(_projects, _members, _accounts, user);

    [Fact]
    public async Task Owner_AddsCollaboratorAndActivity()
    {
        var handler = AddHandler(User(_ownerId, RoleNames.Researcher));

        var dto = await handler.Handle(
            new AddProjectMemberCommand(_project.Id, _researcherId, "Collaborator"),
            CancellationToken.None);

        Assert.Equal("Collaborator", dto.Role);
        Assert.Equal("Researcher", dto.DisplayName);
        Assert.Equal(2, _members.Members.Count);
        Assert.Contains(_activities.Activities, a => a.Type == ProjectActivityType.MemberAdded);
    }

    [Fact]
    public async Task Administrator_AddsMemberWithoutBeingOwner()
    {
        var handler = AddHandler(User(_adminId, RoleNames.Administrator));

        var dto = await handler.Handle(
            new AddProjectMemberCommand(_project.Id, _researcherId, "Viewer"),
            CancellationToken.None);

        Assert.Equal("Viewer", dto.Role);
    }

    [Fact]
    public async Task Add_RequiresManageMembersPermission()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _researcherId, ProjectRole.Collaborator));
        var handler = AddHandler(User(_researcherId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _reviewerId, "Reviewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Add_CollaboratorNeedsGlobalResearcherRole()
    {
        var handler = AddHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<RequestValidationException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _reviewerId, "Collaborator"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Add_ReviewerNeedsGlobalReviewerRole()
    {
        var handler = AddHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<RequestValidationException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _adminId, "Reviewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Add_OwnerCannotAssignSelfAsReviewer()
    {
        var reviewerAccount = _accounts.Accounts[0] with { Roles = [RoleNames.Researcher, RoleNames.Reviewer] };
        _accounts.Accounts[0] = reviewerAccount;

        var handler = AddHandler(User(_ownerId, RoleNames.Researcher, RoleNames.Reviewer));

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _ownerId, "Reviewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Add_InactiveAccountIsRejected()
    {
        _accounts.Accounts[1] = _accounts.Accounts[1] with { IsActive = false };
        var handler = AddHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<RequestValidationException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _researcherId, "Viewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Add_OwnerRoleIsRejected()
    {
        var handler = AddHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<RequestValidationException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _researcherId, "Owner"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Add_DuplicateMemberIsRejected()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _researcherId, ProjectRole.Viewer));
        var handler = AddHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ConflictException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _researcherId, "Collaborator"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Add_ArchivedProjectIsRejected()
    {
        _project.Archive();
        var handler = AddHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ConflictException>(() => handler.Handle(
            new AddProjectMemberCommand(_project.Id, _researcherId, "Viewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task ChangeRole_OwnerRowIsImmutable()
    {
        var handler = ChangeHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ConflictException>(() => handler.Handle(
            new ChangeProjectMemberRoleCommand(_project.Id, _ownerId, "Viewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task ChangeRole_RejectsSelfReviewerAssignment()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _adminId, ProjectRole.Viewer));
        _accounts.Accounts[3] = _accounts.Accounts[3] with { Roles = [RoleNames.Administrator, RoleNames.Reviewer] };

        var handler = ChangeHandler(User(_adminId, RoleNames.Administrator, RoleNames.Reviewer));

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new ChangeProjectMemberRoleCommand(_project.Id, _adminId, "Reviewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task ChangeRole_PendingReviewerCannotBeDemoted()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _reviewerId, ProjectRole.Reviewer));
        _project.SubmitForReview();
        await _reviews.AddRangeAsync(
        [
            ProjectReview.Create(_project.Id, 1, _reviewerId, _ownerId)
        ]);

        var handler = ChangeHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ConflictException>(() => handler.Handle(
            new ChangeProjectMemberRoleCommand(_project.Id, _reviewerId, "Viewer"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Remove_OwnerAndPendingReviewerAreRejected()
    {
        var handler = RemoveHandler(User(_ownerId, RoleNames.Researcher));

        await Assert.ThrowsAsync<ConflictException>(() =>
            handler.Handle(new RemoveProjectMemberCommand(_project.Id, _ownerId), CancellationToken.None));

        await _members.AddAsync(ProjectMember.Create(_project.Id, _reviewerId, ProjectRole.Reviewer));
        _project.SubmitForReview();
        await _reviews.AddRangeAsync(
        [
            ProjectReview.Create(_project.Id, 1, _reviewerId, _ownerId)
        ]);

        await Assert.ThrowsAsync<ConflictException>(() =>
            handler.Handle(new RemoveProjectMemberCommand(_project.Id, _reviewerId), CancellationToken.None));
    }

    [Fact]
    public async Task Remove_MemberWritesActivity()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _researcherId, ProjectRole.Viewer));
        var handler = RemoveHandler(User(_ownerId, RoleNames.Researcher));

        await handler.Handle(
            new RemoveProjectMemberCommand(_project.Id, _researcherId),
            CancellationToken.None);

        Assert.DoesNotContain(_members.Members, member => member.UserId == _researcherId);
        Assert.Contains(_activities.Activities, a => a.Type == ProjectActivityType.MemberRemoved);
    }

    [Fact]
    public async Task List_OwnerSeesMembersAndNonMemberIsForbidden()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _researcherId, ProjectRole.Collaborator));
        var ownerHandler = ListHandler(User(_ownerId, RoleNames.Researcher));

        var members = await ownerHandler.Handle(
            new ListProjectMembersQuery(_project.Id),
            CancellationToken.None);

        Assert.Equal(2, members.Count);
        Assert.Equal("Owner", members[0].Role);

        var outsiderHandler = ListHandler(User(Guid.CreateVersion7(), RoleNames.Reviewer));

        await Assert.ThrowsAsync<ForbiddenException>(() => outsiderHandler.Handle(
            new ListProjectMembersQuery(_project.Id),
            CancellationToken.None));
    }

    [Fact]
    public async Task List_ViewerMemberCanReadMembers()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _researcherId, ProjectRole.Viewer));
        var handler = ListHandler(User(_researcherId, RoleNames.Researcher));

        var members = await handler.Handle(new ListProjectMembersQuery(_project.Id), CancellationToken.None);

        Assert.Equal(2, members.Count);
    }
}
