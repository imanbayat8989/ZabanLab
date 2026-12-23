using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.Projects.Reviews.ListMyReviews;
using ZabanLab.Application.Modules.Projects.Reviews.ListProjectReviews;
using ZabanLab.Application.Modules.Projects.Reviews.SubmitProjectForReview;
using ZabanLab.Application.Modules.Projects.Reviews.SubmitReviewDecision;
using ZabanLab.Application.Modules.Projects.Reviews.WithdrawProjectReview;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class ReviewWorkflowHandlerTests
{
    private readonly InMemoryResearchProjectRepository _projects = new();
    private readonly InMemoryProjectMemberRepository _members = new();
    private readonly InMemoryProjectReviewRepository _reviews = new();
    private readonly InMemoryProjectActivityRepository _activities = new();
    private readonly InMemoryProjectWorkflowExecutor _workflow = new();
    private readonly FakeUserAccountService _accounts = new();
    private readonly FixedClock _clock = FixedClock.Default;

    private readonly Guid _ownerId = Guid.CreateVersion7();
    private readonly Guid _reviewerOneId = Guid.CreateVersion7();
    private readonly Guid _reviewerTwoId = Guid.CreateVersion7();
    private readonly Guid _researcherId = Guid.CreateVersion7();
    private readonly Guid _adminId = Guid.CreateVersion7();
    private readonly Guid _adminReviewerId = Guid.CreateVersion7();
    private readonly ResearchProject _project;

    public ReviewWorkflowHandlerTests()
    {
        _project = ResearchProject.Create("Review workflow study", null, _ownerId);
        _project.Activate();
        _projects.AddAsync(_project).GetAwaiter().GetResult();

        _members.AddAsync(ProjectMember.Create(_project.Id, _ownerId, ProjectRole.Owner))
            .GetAwaiter().GetResult();
        _members.AddAsync(ProjectMember.Create(_project.Id, _reviewerOneId, ProjectRole.Reviewer))
            .GetAwaiter().GetResult();
        _members.AddAsync(ProjectMember.Create(_project.Id, _reviewerTwoId, ProjectRole.Reviewer))
            .GetAwaiter().GetResult();

        _accounts.Accounts.Add(new UserAccount(
            _ownerId, "owner@example.org", "owner@example.org", "Owner", true,
            [RoleNames.Researcher], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _reviewerOneId, "reviewer1@example.org", "reviewer1@example.org", "Reviewer One", true,
            [RoleNames.Reviewer], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _reviewerTwoId, "reviewer2@example.org", "reviewer2@example.org", "Reviewer Two", true,
            [RoleNames.Reviewer], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _researcherId, "researcher@example.org", "researcher@example.org", "Researcher", true,
            [RoleNames.Researcher], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _adminId, "admin@example.org", "admin@example.org", "Admin", true,
            [RoleNames.Administrator], _clock.UtcNow));
        _accounts.Accounts.Add(new UserAccount(
            _adminReviewerId, "adminreviewer@example.org", "adminreviewer@example.org", "Admin Reviewer", true,
            [RoleNames.Administrator, RoleNames.Reviewer], _clock.UtcNow));
    }

    private static FakeCurrentUser User(Guid id, params string[] roles) =>
        new() { UserId = id, Roles = new HashSet<string>(roles, StringComparer.Ordinal) };

    private FakeCurrentUser Owner() => User(_ownerId, RoleNames.Researcher);

    private SubmitProjectForReviewCommandHandler SubmitHandler(FakeCurrentUser user) =>
        new(_projects, _members, _reviews, _activities, _workflow, _accounts, user, _clock);

    private WithdrawProjectReviewCommandHandler WithdrawHandler(FakeCurrentUser user) =>
        new(_projects, _members, _reviews, _activities, _workflow, user, _clock);

    private SubmitReviewDecisionCommandHandler DecisionHandler(FakeCurrentUser user) =>
        new(_projects, _members, _reviews, _activities, _workflow, _accounts, user, _clock);

    private ListProjectReviewsQueryHandler ListHandler(FakeCurrentUser user) =>
        new(_projects, _members, _reviews, user);

    private ListMyReviewsQueryHandler MyReviewsHandler(FakeCurrentUser user) =>
        new(_projects, _reviews, user);

    private async Task<(int Round, ProjectReview ReviewerOne, ProjectReview ReviewerTwo)> SubmitValidRoundAsync()
    {
        var dto = await SubmitHandler(Owner()).Handle(
            new SubmitProjectForReviewCommand(_project.Id),
            CancellationToken.None);

        Assert.Equal("UnderReview", dto.Status);
        var round = _project.ReviewRound;
        var reviews = _reviews.Reviews.Where(r => r.Round == round).ToArray();

        return (
            round,
            reviews.Single(r => r.ReviewerUserId == _reviewerOneId),
            reviews.Single(r => r.ReviewerUserId == _reviewerTwoId));
    }

    [Fact]
    public async Task Submit_WithoutReviewerMembersReturnsValidationError()
    {
        var project = ResearchProject.Create("No reviewers", null, _ownerId);
        project.Activate();
        await _projects.AddAsync(project);

        var exception = await Assert.ThrowsAsync<RequestValidationException>(() =>
            SubmitHandler(Owner()).Handle(
                new SubmitProjectForReviewCommand(project.Id),
                CancellationToken.None));

        Assert.True(exception.Errors.ContainsKey("Reviewers"));
    }

    [Fact]
    public async Task Submit_WithInactiveReviewerReturnsValidationError()
    {
        _accounts.Accounts[2] = _accounts.Accounts[2] with { IsActive = false };

        var exception = await Assert.ThrowsAsync<RequestValidationException>(() =>
            SubmitHandler(Owner()).Handle(
                new SubmitProjectForReviewCommand(_project.Id),
                CancellationToken.None));

        Assert.Contains(exception.Errors["Reviewers"], message => message.Contains("not active"));
        Assert.Equal(ProjectStatus.Active, _project.Status);
        Assert.Equal(0, _project.ReviewRound);
    }

    [Fact]
    public async Task Submit_WithReviewerThatLostGlobalRoleReturnsValidationError()
    {
        _accounts.Accounts[2] = _accounts.Accounts[2] with { Roles = [RoleNames.Researcher] };

        var exception = await Assert.ThrowsAsync<RequestValidationException>(() =>
            SubmitHandler(Owner()).Handle(
                new SubmitProjectForReviewCommand(_project.Id),
                CancellationToken.None));

        Assert.Contains(exception.Errors["Reviewers"], message => message.Contains("global Reviewer"));
    }

    [Fact]
    public async Task Submit_WithOneValidAndOneInvalidReviewerRejectsWholeSubmission()
    {
        _accounts.Accounts[2] = _accounts.Accounts[2] with { IsActive = false };

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            SubmitHandler(Owner()).Handle(
                new SubmitProjectForReviewCommand(_project.Id),
                CancellationToken.None));

        Assert.Empty(_reviews.Reviews);
        Assert.Empty(_activities.Activities);
    }

    [Fact]
    public async Task Submit_WithEligibleReviewersCreatesRoundAndAssignments()
    {
        var result = await SubmitHandler(Owner()).Handle(
            new SubmitProjectForReviewCommand(_project.Id),
            CancellationToken.None);

        Assert.Equal("UnderReview", result.Status);
        Assert.Equal(1, _project.ReviewRound);
        Assert.Equal(2, _reviews.Reviews.Count);
        Assert.All(_reviews.Reviews, review =>
        {
            Assert.Equal(1, review.Round);
            Assert.Equal(ReviewStatus.Pending, review.Status);
        });
        Assert.Contains(_activities.Activities, activity =>
            activity.Type == ProjectActivityType.SubmittedForReview);
    }

    [Fact]
    public async Task Submit_SecondTimeWhileUnderReviewIsConflict()
    {
        await SubmitValidRoundAsync();

        await Assert.ThrowsAsync<DomainException>(() =>
            SubmitHandler(Owner()).Handle(
                new SubmitProjectForReviewCommand(_project.Id),
                CancellationToken.None));

        Assert.Equal(1, _project.ReviewRound);
        Assert.Equal(2, _reviews.Reviews.Count);
    }

    [Fact]
    public async Task Submit_DraftProjectIsConflict()
    {
        var project = ResearchProject.Create("Draft project", null, _ownerId);
        await _projects.AddAsync(project);

        await Assert.ThrowsAsync<DomainException>(() =>
            SubmitHandler(Owner()).Handle(
                new SubmitProjectForReviewCommand(project.Id),
                CancellationToken.None));
    }

    [Fact]
    public async Task Withdraw_CancelsPendingReviewsAndKeepsRound()
    {
        await SubmitValidRoundAsync();

        var result = await WithdrawHandler(Owner()).Handle(
            new WithdrawProjectReviewCommand(_project.Id),
            CancellationToken.None);

        Assert.Equal("Active", result.Status);
        Assert.Equal(1, _project.ReviewRound);
        Assert.All(_reviews.Reviews, review => Assert.Equal(ReviewStatus.Cancelled, review.Status));
        Assert.Contains(_activities.Activities, activity =>
            activity.Type == ProjectActivityType.ReviewWithdrawn);
    }

    [Fact]
    public async Task Withdraw_NotUnderReviewIsConflict()
    {
        await Assert.ThrowsAsync<DomainException>(() =>
            WithdrawHandler(Owner()).Handle(
                new WithdrawProjectReviewCommand(_project.Id),
                CancellationToken.None));
    }

    [Fact]
    public async Task WithdrawAndResubmit_CreatesNextMonotonicRoundWithoutDuplicates()
    {
        await SubmitValidRoundAsync();
        await WithdrawHandler(Owner()).Handle(
            new WithdrawProjectReviewCommand(_project.Id),
            CancellationToken.None);

        await SubmitHandler(Owner()).Handle(
            new SubmitProjectForReviewCommand(_project.Id),
            CancellationToken.None);

        Assert.Equal(2, _project.ReviewRound);
        Assert.Equal(4, _reviews.Reviews.Count);
        Assert.Equal(2, _reviews.Reviews.Count(r => r.Round == 1 && r.Status == ReviewStatus.Cancelled));
        Assert.Equal(2, _reviews.Reviews.Count(r => r.Round == 2 && r.Status == ReviewStatus.Pending));
    }

    [Fact]
    public async Task RequestChanges_CancelsOtherPendingReviewsAndResubmissionStartsNewRound()
    {
        var (round, reviewerOne, reviewerTwo) = await SubmitValidRoundAsync();

        var dto = await DecisionHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
            new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "RequestChanges", "Add data sources"),
            CancellationToken.None);

        Assert.Equal("ChangesRequested", dto.Status);
        Assert.Equal(ProjectStatus.ChangesRequested, _project.Status);
        Assert.Equal(ReviewStatus.Cancelled, reviewerTwo.Status);
        Assert.Equal(round, reviewerOne.Round);

        var submit = await SubmitHandler(Owner()).Handle(
            new SubmitProjectForReviewCommand(_project.Id),
            CancellationToken.None);

        Assert.Equal("UnderReview", submit.Status);
        Assert.Equal(2, _project.ReviewRound);
        Assert.Equal(1, _reviews.Reviews.Count(r => r.Round == 1 && r.Status == ReviewStatus.ChangesRequested));
        Assert.Equal(1, _reviews.Reviews.Count(r => r.Round == 1 && r.Status == ReviewStatus.Cancelled));
        Assert.Equal(2, _reviews.Reviews.Count(r => r.Round == 2 && r.Status == ReviewStatus.Pending));
    }

    [Fact]
    public async Task RequestChanges_RequiresComment()
    {
        var (_, reviewerOne, _) = await SubmitValidRoundAsync();

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            DecisionHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
                new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "RequestChanges", " "),
                CancellationToken.None));
    }

    [Fact]
    public async Task Approve_LastPendingReviewerApprovesProject()
    {
        var (_, reviewerOne, reviewerTwo) = await SubmitValidRoundAsync();

        await DecisionHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
            new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "Approve", "Good"),
            CancellationToken.None);

        Assert.Equal(ProjectStatus.UnderReview, _project.Status);

        var dto = await DecisionHandler(User(_reviewerTwoId, RoleNames.Reviewer)).Handle(
            new SubmitReviewDecisionCommand(_project.Id, reviewerTwo.Id, "Approve"),
            CancellationToken.None);

        Assert.Equal("Approved", dto.Status);
        Assert.Equal(ProjectStatus.Approved, _project.Status);
    }

    [Fact]
    public async Task Decision_NonAssignedReviewerIsForbidden()
    {
        var (_, reviewerOne, reviewerTwo) = await SubmitValidRoundAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            DecisionHandler(User(_reviewerTwoId, RoleNames.Reviewer)).Handle(
                new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "Approve"),
                CancellationToken.None));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            DecisionHandler(User(_researcherId, RoleNames.Researcher)).Handle(
                new SubmitReviewDecisionCommand(_project.Id, reviewerTwo.Id, "Approve"),
                CancellationToken.None));
    }

    [Fact]
    public async Task Decision_ReviewerWhoLostGlobalRoleIsForbidden()
    {
        var (_, reviewerOne, _) = await SubmitValidRoundAsync();
        _accounts.Accounts[1] = _accounts.Accounts[1] with { Roles = [RoleNames.Researcher] };

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            DecisionHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
                new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "Approve"),
                CancellationToken.None));
    }

    [Fact]
    public async Task AdministratorWithoutReviewerRoleCannotDecideEvenIfAssigned()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _adminId, ProjectRole.Reviewer));
        var round = _project.SubmitForReview();
        var review = ProjectReview.Create(_project.Id, round, _adminId, _ownerId);
        await _reviews.AddRangeAsync([review]);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            DecisionHandler(User(_adminId, RoleNames.Administrator)).Handle(
                new SubmitReviewDecisionCommand(_project.Id, review.Id, "Approve"),
                CancellationToken.None));

        Assert.Equal(ReviewStatus.Pending, review.Status);
        Assert.Equal(ProjectStatus.UnderReview, _project.Status);
    }

    [Fact]
    public async Task AdministratorWithReviewerRolesCannotDecideAnotherReviewersAssignment()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _adminReviewerId, ProjectRole.Reviewer));
        var (_, reviewerOne, _) = await SubmitValidRoundAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            DecisionHandler(User(_adminReviewerId, RoleNames.Administrator, RoleNames.Reviewer)).Handle(
                new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "Approve"),
                CancellationToken.None));
    }

    [Fact]
    public async Task AdministratorWhoIsIndependentlyAssignedReviewerCanDecide()
    {
        await _members.AddAsync(ProjectMember.Create(_project.Id, _adminReviewerId, ProjectRole.Reviewer));
        await SubmitValidRoundAsync();
        var assigned = _reviews.Reviews.Single(review => review.ReviewerUserId == _adminReviewerId);

        var dto = await DecisionHandler(
                User(_adminReviewerId, RoleNames.Administrator, RoleNames.Reviewer))
            .Handle(
                new SubmitReviewDecisionCommand(_project.Id, assigned.Id, "Approve", "Admin review"),
                CancellationToken.None);

        Assert.Equal("Approved", dto.Status);
        Assert.Equal(ReviewStatus.Approved, assigned.Status);
    }

    [Fact]
    public async Task Decision_AlreadyDecidedReviewIsConflict()
    {
        var (_, reviewerOne, _) = await SubmitValidRoundAsync();

        await DecisionHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
            new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "Approve"),
            CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() =>
            DecisionHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
                new SubmitReviewDecisionCommand(_project.Id, reviewerOne.Id, "Approve"),
                CancellationToken.None));
    }

    [Fact]
    public async Task ListReviews_OwnerSeesAllAndReviewerSeesOwn()
    {
        await SubmitValidRoundAsync();

        var ownerResult = await ListHandler(Owner()).Handle(
            new ListProjectReviewsQuery(_project.Id),
            CancellationToken.None);

        Assert.Equal(2, ownerResult.Count);

        var reviewerResult = await ListHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
            new ListProjectReviewsQuery(_project.Id),
            CancellationToken.None);

        Assert.Single(reviewerResult);
        Assert.Equal(_reviewerOneId, reviewerResult[0].ReviewerUserId);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            ListHandler(User(_researcherId, RoleNames.Researcher)).Handle(
                new ListProjectReviewsQuery(_project.Id),
                CancellationToken.None));
    }

    [Fact]
    public async Task ListReviews_NonAdminIncludeDeletedIsForbidden()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            ListHandler(Owner()).Handle(
                new ListProjectReviewsQuery(_project.Id, IncludeDeleted: true),
                CancellationToken.None));
    }

    [Fact]
    public async Task MyReviews_ReturnsAssignmentsForGlobalReviewerOnly()
    {
        await SubmitValidRoundAsync();

        var result = await MyReviewsHandler(User(_reviewerOneId, RoleNames.Reviewer)).Handle(
            new ListMyReviewsQuery(),
            CancellationToken.None);

        Assert.Single(result.Items);
        Assert.Equal(_reviewerOneId, result.Items[0].ReviewerUserId);
        Assert.Equal("Review workflow study", result.Items[0].ProjectName);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            MyReviewsHandler(User(_ownerId, RoleNames.Researcher)).Handle(
                new ListMyReviewsQuery(),
                CancellationToken.None));
    }
}
