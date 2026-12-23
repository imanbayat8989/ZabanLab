using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.Activity.GetProjectActivity;
using ZabanLab.Application.Modules.Projects.Audit.ListDeletedProjects;
using ZabanLab.Application.Modules.Projects.DeleteProject;
using ZabanLab.Application.Modules.Projects.UpdateProject;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class ProjectAuditAndCollaborationTests
{
    private readonly InMemoryResearchProjectRepository _projects = new();
    private readonly InMemoryProjectMemberRepository _members = new();
    private readonly InMemoryProjectActivityRepository _activities = new();
    private readonly InMemoryProjectWorkflowExecutor _workflow = new();
    private readonly FixedClock _clock = FixedClock.Default;
    private readonly Guid _ownerId = Guid.CreateVersion7();
    private readonly Guid _collaboratorId = Guid.CreateVersion7();
    private readonly Guid _viewerId = Guid.CreateVersion7();
    private readonly Guid _adminId = Guid.CreateVersion7();
    private readonly Guid _reviewerId = Guid.CreateVersion7();
    private readonly ResearchProject _project;

    public ProjectAuditAndCollaborationTests()
    {
        _project = ResearchProject.Create("Audit study", "Initial", _ownerId);
        _project.Activate();
        _projects.AddAsync(_project).GetAwaiter().GetResult();
        _members.AddAsync(ProjectMember.Create(_project.Id, _ownerId, ProjectRole.Owner))
            .GetAwaiter().GetResult();
        _members.AddAsync(ProjectMember.Create(_project.Id, _collaboratorId, ProjectRole.Collaborator))
            .GetAwaiter().GetResult();
        _members.AddAsync(ProjectMember.Create(_project.Id, _viewerId, ProjectRole.Viewer))
            .GetAwaiter().GetResult();
    }

    private static FakeCurrentUser User(Guid id, params string[] roles) =>
        new() { UserId = id, Roles = new HashSet<string>(roles, StringComparer.Ordinal) };

    private UpdateProjectCommandHandler UpdateHandler(FakeCurrentUser user) =>
        new(_projects, _members, _activities, _workflow, user, _clock);

    private DeleteProjectCommandHandler DeleteHandler(FakeCurrentUser user) =>
        new(_projects, _activities, _workflow, user, _clock);

    private GetProjectActivityQueryHandler ActivityHandler(FakeCurrentUser user) =>
        new(_projects, _members, _activities, user);

    private ListDeletedProjectsQueryHandler DeletedListHandler(FakeCurrentUser user) =>
        new(_projects, user);

    [Fact]
    public async Task Collaborator_EditsContentButCannotChangeStatus()
    {
        var collaborator = User(_collaboratorId, RoleNames.Researcher);

        var edited = await UpdateHandler(collaborator).Handle(
            new UpdateProjectCommand(_project.Id, "Collaborator edit", "Updated", null, null, null),
            CancellationToken.None);

        Assert.Equal("Collaborator edit", edited.Name);
        Assert.Contains(_activities.Activities, activity =>
            activity.Type == ProjectActivityType.ProjectUpdated);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            UpdateHandler(collaborator).Handle(
                new UpdateProjectCommand(_project.Id, "Collaborator edit", "Updated", null, null, "Archived"),
                CancellationToken.None));
    }

    [Fact]
    public async Task Owner_StatusChangeWritesStatusChangedActivity()
    {
        var owner = User(_ownerId, RoleNames.Researcher);

        var result = await UpdateHandler(owner).Handle(
            new UpdateProjectCommand(_project.Id, _project.Name, _project.Description, null, null, "Archived"),
            CancellationToken.None);

        Assert.Equal("Archived", result.Status);
        Assert.Contains(_activities.Activities, activity =>
            activity.Type == ProjectActivityType.StatusChanged);
    }

    [Fact]
    public async Task Update_UnderReviewProjectContentIsLocked()
    {
        _project.SubmitForReview();
        var owner = User(_ownerId, RoleNames.Researcher);

        await Assert.ThrowsAsync<DomainException>(() =>
            UpdateHandler(owner).Handle(
                new UpdateProjectCommand(_project.Id, "Changed during review", null, null, null, null),
                CancellationToken.None));
    }

    [Fact]
    public async Task Update_WorkflowStatusThroughPutIsRejected()
    {
        var owner = User(_ownerId, RoleNames.Researcher);

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            UpdateHandler(owner).Handle(
                new UpdateProjectCommand(_project.Id, _project.Name, null, null, null, "Approved"),
                CancellationToken.None));
    }

    [Fact]
    public async Task Member_CanReadActivity_GlobalReviewerNonMemberCannot()
    {
        var viewer = User(_viewerId, RoleNames.Researcher);

        var allowed = await ActivityHandler(viewer).Handle(
            new GetProjectActivityQuery(_project.Id),
            CancellationToken.None);

        Assert.Equal(0, allowed.TotalCount);

        var outsider = User(_reviewerId, RoleNames.Reviewer);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            ActivityHandler(outsider).Handle(
                new GetProjectActivityQuery(_project.Id),
                CancellationToken.None));
    }

    [Fact]
    public async Task Delete_SoftDeletesAndAdminCanAuditHistory()
    {
        var owner = User(_ownerId, RoleNames.Researcher);
        var admin = User(_adminId, RoleNames.Administrator);

        await DeleteHandler(owner).Handle(new DeleteProjectCommand(_project.Id), CancellationToken.None);

        Assert.True(_project.IsDeleted);
        Assert.Null(await _projects.GetByIdAsync(_project.Id));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            ActivityHandler(owner).Handle(new GetProjectActivityQuery(_project.Id), CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            ActivityHandler(owner).Handle(
                new GetProjectActivityQuery(_project.Id, IncludeDeleted: true),
                CancellationToken.None));

        var audit = await ActivityHandler(admin).Handle(
            new GetProjectActivityQuery(_project.Id, IncludeDeleted: true),
            CancellationToken.None);

        Assert.Contains(audit.Items, activity => activity.Type == "ProjectDeleted");

        var deleted = await DeletedListHandler(admin).Handle(
            new ListDeletedProjectsQuery(),
            CancellationToken.None);

        var item = Assert.Single(deleted.Items, project => project.Id == _project.Id);
        Assert.NotNull(item.DeletedAtUtc);
        Assert.Equal(_ownerId, item.DeletedByUserId);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            DeletedListHandler(owner).Handle(new ListDeletedProjectsQuery(), CancellationToken.None));
    }

    [Fact]
    public async Task DeletedProject_IsHiddenWithoutIncludeDeleted()
    {
        _project.MarkDeleted(_clock.UtcNow, _ownerId);
        var admin = User(_adminId, RoleNames.Administrator);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            ActivityHandler(admin).Handle(new GetProjectActivityQuery(_project.Id), CancellationToken.None));
    }
}
