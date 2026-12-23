using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.UnitTests.Domain;

public sealed class ProjectWorkflowDomainTests
{
    private readonly Guid _ownerId = Guid.CreateVersion7();

    private ResearchProject NewProject() =>
        ResearchProject.Create("Review study", null, _ownerId);

    [Fact]
    public void SubmitForReview_StartsFirstRound()
    {
        var project = NewProject();
        project.Activate();

        var round = project.SubmitForReview();

        Assert.Equal(1, round);
        Assert.Equal(1, project.ReviewRound);
        Assert.Equal(ProjectStatus.UnderReview, project.Status);
    }

    [Fact]
    public void SubmitForReview_IsRejectedFromDraft()
    {
        var project = NewProject();

        Assert.Throws<DomainException>(() => project.SubmitForReview());
    }

    [Fact]
    public void WithdrawAndResubmit_IncreasesRound()
    {
        var project = NewProject();
        project.Activate();
        project.SubmitForReview();

        project.WithdrawFromReview();

        Assert.Equal(ProjectStatus.Active, project.Status);
        Assert.Equal(1, project.ReviewRound);

        var round = project.SubmitForReview();
        Assert.Equal(2, round);
    }

    [Fact]
    public void RequestChangesAndResubmit_IncreasesRound()
    {
        var project = NewProject();
        project.Activate();
        project.SubmitForReview();

        project.RequestChanges();
        Assert.Equal(ProjectStatus.ChangesRequested, project.Status);

        var round = project.SubmitForReview();
        Assert.Equal(2, round);
        Assert.Equal(ProjectStatus.UnderReview, project.Status);
    }

    [Fact]
    public void Approve_SetsApprovedAndLocksContent()
    {
        var project = NewProject();
        project.Activate();
        project.SubmitForReview();

        project.ApproveReview();

        Assert.Equal(ProjectStatus.Approved, project.Status);
        Assert.Throws<DomainException>(() =>
            project.UpdateDetails("Changed", null, null, null));
    }

    [Fact]
    public void ContentEdit_IsRejectedWhileUnderReview()
    {
        var project = NewProject();
        project.Activate();
        project.SubmitForReview();

        Assert.Throws<DomainException>(() =>
            project.UpdateDetails("Changed", null, null, null));
    }

    [Fact]
    public void ChangeStatus_CannotBypassReviewWorkflow()
    {
        var project = NewProject();
        project.Activate();

        Assert.Throws<DomainException>(() => project.ChangeStatus(ProjectStatus.UnderReview));
        Assert.Throws<DomainException>(() => project.ChangeStatus(ProjectStatus.Approved));
        Assert.Throws<DomainException>(() => project.ChangeStatus(ProjectStatus.ChangesRequested));
    }

    [Fact]
    public void ChangeStatus_ActiveCannotReturnToDraft()
    {
        var project = NewProject();
        project.Activate();

        Assert.Throws<DomainException>(() => project.ChangeStatus(ProjectStatus.Draft));
    }

    [Fact]
    public void ArchivedProject_IsTerminal()
    {
        var project = NewProject();
        project.Archive();

        Assert.Throws<DomainException>(() => project.ChangeStatus(ProjectStatus.Active));
        Assert.Throws<DomainException>(() => project.SubmitForReview());
    }

    [Fact]
    public void MarkDeleted_SetsSoftDeleteFieldsAndBlocksChanges()
    {
        var project = NewProject();
        var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        project.MarkDeleted(at, _ownerId);

        Assert.True(project.IsDeleted);
        Assert.Equal(at, project.DeletedAtUtc);
        Assert.Equal(_ownerId, project.DeletedByUserId);
        Assert.Throws<DomainException>(() => project.Rename("New name"));
        Assert.Throws<DomainException>(() => project.MarkDeleted(at, _ownerId));
    }

    [Fact]
    public void ProjectMember_OwnerRoleCannotChange()
    {
        var owner = ProjectMember.Create(Guid.CreateVersion7(), _ownerId, ProjectRole.Owner);

        Assert.Throws<DomainException>(() => owner.ChangeRole(ProjectRole.Collaborator));
    }

    [Fact]
    public void ProjectMember_CannotBecomeOwner()
    {
        var member = ProjectMember.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), ProjectRole.Viewer);

        Assert.Throws<DomainException>(() => member.ChangeRole(ProjectRole.Owner));
    }

    [Fact]
    public void ProjectReview_DecideOnlyOnce()
    {
        var review = ProjectReview.Create(Guid.CreateVersion7(), 1, Guid.CreateVersion7(), _ownerId);
        var at = DateTimeOffset.UtcNow;

        review.Approve("Looks good", at);

        Assert.Equal(ReviewStatus.Approved, review.Status);
        Assert.Equal("Looks good", review.Comment);
        Assert.Equal(at, review.DecidedAtUtc);
        Assert.Throws<DomainException>(() => review.RequestChanges("Too late", at));
    }

    [Fact]
    public void ProjectReview_RequestChangesNeedsComment()
    {
        var review = ProjectReview.Create(Guid.CreateVersion7(), 1, Guid.CreateVersion7(), _ownerId);

        Assert.Throws<DomainValidationException>(() => review.RequestChanges("   ", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void ProjectActivity_RejectsTooLongSummary()
    {
        var summary = new string('a', ProjectActivity.SummaryMaxLength + 1);

        Assert.Throws<DomainValidationException>(() => ProjectActivity.Create(
            Guid.CreateVersion7(),
            _ownerId,
            ProjectActivityType.ProjectUpdated,
            summary,
            DateTimeOffset.UtcNow));
    }

    [Fact]
    public void PermissionRules_EnforceCollaborationMatrix()
    {
        var project = NewProject();
        var memberId = Guid.CreateVersion7();
        var adminId = Guid.CreateVersion7();

        Assert.True(ProjectAccessRules.HasPermission(
            project, memberId, false, false, ProjectRole.Collaborator, ProjectPermission.EditContent));
        Assert.False(ProjectAccessRules.HasPermission(
            project, memberId, false, false, ProjectRole.Viewer, ProjectPermission.EditContent));
        Assert.False(ProjectAccessRules.HasPermission(
            project, memberId, false, false, ProjectRole.Collaborator, ProjectPermission.ViewReviews));
        Assert.True(ProjectAccessRules.HasPermission(
            project, memberId, false, true, ProjectRole.Reviewer, ProjectPermission.ViewReviews));
        Assert.True(ProjectAccessRules.HasPermission(
            project, memberId, false, true, ProjectRole.Reviewer, ProjectPermission.ConductReview));

        // An administrator cannot conduct reviews without the Reviewer member role and global role.
        Assert.False(ProjectAccessRules.HasPermission(
            project, adminId, true, false, null, ProjectPermission.ConductReview));
        Assert.False(ProjectAccessRules.HasPermission(
            project, adminId, true, false, ProjectRole.Owner, ProjectPermission.ConductReview));
        Assert.True(ProjectAccessRules.HasPermission(
            project, adminId, true, false, null, ProjectPermission.ManageMembers));
    }

    [Fact]
    public void Collaborator_CanEditProjectContent()
    {
        var project = NewProject();
        var collaboratorId = Guid.CreateVersion7();

        Assert.True(ProjectAccessRules.CanEdit(project, collaboratorId, false, ProjectRole.Collaborator));
        Assert.False(ProjectAccessRules.CanEdit(project, collaboratorId, false, ProjectRole.Viewer));
        Assert.True(ProjectAccessRules.CanView(project, collaboratorId, false, false, ProjectRole.Viewer));
    }
}
