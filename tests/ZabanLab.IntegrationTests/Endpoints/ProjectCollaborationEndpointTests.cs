using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Persistence;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

[Collection(PostgresCollection.Name)]
public sealed class ProjectCollaborationEndpointTests
{
    private readonly PostgresApiFactory _factory;
    private readonly HttpClient _client;

    public ProjectCollaborationEndpointTests(PostgresApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private sealed record TestUser(HttpClient Client, Guid UserId, string Email);

    private async Task<TestUser> CreateUserAsync(string prefix, params string[] roles)
    {
        var email = ApiTestClient.UniqueEmail(prefix);
        var registered = await _client.RegisterAsync(email);
        registered.EnsureSuccessStatusCode();

        if (roles.Length > 0)
        {
            await _factory.SetRolesAsync(email, roles);
        }

        var session = await _client.LoginAsync(email);
        var client = _factory.CreateClient().WithToken(session.AccessToken);

        return new TestUser(client, session.UserId, email);
    }

    private static async Task<Guid> CreateProjectAsync(HttpClient owner, string name, bool activate = true)
    {
        var created = await owner.PostAsJsonAsync("/api/v1/projects", new
        {
            name,
            description = "Collaboration study",
            objectives = "Test the workflow",
            methodology = "Integration test"
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        if (activate)
        {
            var updated = await owner.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
            {
                name,
                description = "Collaboration study",
                objectives = "Test the workflow",
                methodology = "Integration test",
                status = "Active"
            });

            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        }

        return projectId;
    }

    private static Task<HttpResponseMessage> AddMemberAsync(
        HttpClient caller,
        Guid projectId,
        Guid userId,
        string role) =>
        caller.PostAsJsonAsync($"/api/v1/projects/{projectId}/members", new { userId, role });

    private static async Task<JsonElement[]> ListReviewsAsync(
        HttpClient caller,
        Guid projectId,
        int? round = null,
        bool? includeDeleted = null)
    {
        var query = new List<string>();

        if (round is not null)
        {
            query.Add($"round={round}");
        }

        if (includeDeleted is not null)
        {
            query.Add($"includeDeleted={(includeDeleted.Value ? "true" : "false")}");
        }

        var url = $"/api/v1/projects/{projectId}/reviews" +
                  (query.Count > 0 ? "?" + string.Join("&", query) : string.Empty);

        var response = await caller.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.ReadJsonAsync()).EnumerateArray().ToArray();
    }

    private static Guid FindReviewId(JsonElement[] reviews, Guid reviewerUserId) =>
        reviews.Single(review =>
            review.GetProperty("reviewerUserId").GetGuid() == reviewerUserId)
            .GetProperty("id").GetGuid();

    private static Task<HttpResponseMessage> DecideAsync(
        HttpClient reviewer,
        Guid projectId,
        Guid reviewId,
        string decision,
        string? comment = null) =>
        reviewer.PostAsJsonAsync(
            $"/api/v1/projects/{projectId}/reviews/{reviewId}/decision",
            new { decision, comment });

    [Fact]
    public async Task Members_OwnerManagesAndRolesAreEnforced()
    {
        var owner = await CreateUserAsync("members-owner");
        var collaborator = await CreateUserAsync("members-collab");
        var reviewer = await CreateUserAsync("members-reviewer", RoleNames.Reviewer);
        var viewer = await CreateUserAsync("members-viewer");
        var outsider = await CreateUserAsync("members-outsider");
        var reviewerOutsider = await CreateUserAsync("members-rev-out", RoleNames.Reviewer);

        var projectId = await CreateProjectAsync(owner.Client, "Membership rules");

        Assert.Equal(HttpStatusCode.Created,
            (await AddMemberAsync(owner.Client, projectId, collaborator.UserId, "Collaborator")).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Reviewer")).StatusCode);
        Assert.Equal(HttpStatusCode.Created,
            (await AddMemberAsync(owner.Client, projectId, viewer.UserId, "Viewer")).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await AddMemberAsync(owner.Client, projectId, collaborator.UserId, "Viewer")).StatusCode);

        // A global Researcher cannot be a project Reviewer.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AddMemberAsync(owner.Client, projectId, outsider.UserId, "Reviewer")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await AddMemberAsync(owner.Client, projectId, outsider.UserId, "Owner")).StatusCode);

        var list = await collaborator.Client.GetAsync($"/api/v1/projects/{projectId}/members");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(4, (await list.ReadJsonAsync()).GetArrayLength());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.Client.GetAsync($"/api/v1/projects/{projectId}/members")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewerOutsider.Client.GetAsync($"/api/v1/projects/{projectId}/members")).StatusCode);

        // Collaborators cannot manage members.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await AddMemberAsync(collaborator.Client, projectId, outsider.UserId, "Viewer")).StatusCode);

        var changed = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/members/{viewer.UserId}",
            new { role = "Collaborator" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("Collaborator", (await changed.ReadJsonAsync()).GetProperty("role").GetString());

        var changeOwner = await owner.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/members/{owner.UserId}",
            new { role = "Viewer" });
        Assert.Equal(HttpStatusCode.Conflict, changeOwner.StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await owner.Client.DeleteAsync($"/api/v1/projects/{projectId}/members/{owner.UserId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await owner.Client.DeleteAsync($"/api/v1/projects/{projectId}/members/{viewer.UserId}")).StatusCode);
    }

    [Fact]
    public async Task Members_AdminSelfAssignmentAndPendingReviewerRules()
    {
        var adminReviewer = await CreateUserAsync(
            "members-admin-both",
            RoleNames.Administrator,
            RoleNames.Reviewer);
        var reviewer = await CreateUserAsync("members-pending", RoleNames.Reviewer);

        var projectId = await CreateProjectAsync(adminReviewer.Client, "Admin reviewer rules");

        // An owner or administrator cannot assign themselves as Reviewer.
        var selfAssign = await AddMemberAsync(
            adminReviewer.Client, projectId, adminReviewer.UserId, "Reviewer");
        Assert.Equal(HttpStatusCode.Forbidden, selfAssign.StatusCode);

        Assert.Equal(HttpStatusCode.Created,
            (await AddMemberAsync(adminReviewer.Client, projectId, reviewer.UserId, "Reviewer")).StatusCode);

        var submit = await adminReviewer.Client.PostAsync(
            $"/api/v1/projects/{projectId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        // A reviewer with a pending review cannot be removed or demoted.
        Assert.Equal(HttpStatusCode.Conflict,
            (await adminReviewer.Client.DeleteAsync(
                $"/api/v1/projects/{projectId}/members/{reviewer.UserId}")).StatusCode);

        var demote = await adminReviewer.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}/members/{reviewer.UserId}",
            new { role = "Viewer" });
        Assert.Equal(HttpStatusCode.Conflict, demote.StatusCode);

        var withdraw = await adminReviewer.Client.PostAsync(
            $"/api/v1/projects/{projectId}/withdraw-review", null);
        Assert.Equal(HttpStatusCode.OK, withdraw.StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await adminReviewer.Client.PutAsJsonAsync(
                $"/api/v1/projects/{projectId}/members/{reviewer.UserId}",
                new { role = "Viewer" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await adminReviewer.Client.DeleteAsync(
                $"/api/v1/projects/{projectId}/members/{reviewer.UserId}")).StatusCode);

        var archive = await adminReviewer.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}",
            new
            {
                name = "Admin reviewer rules",
                description = "Collaboration study",
                objectives = "Test the workflow",
                methodology = "Integration test",
                status = "Archived"
            });
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await AddMemberAsync(adminReviewer.Client, projectId, reviewer.UserId, "Viewer")).StatusCode);
    }

    [Fact]
    public async Task Submit_ValidatesReviewerMembersAgainstIdentityStore()
    {
        var owner = await CreateUserAsync("submit-owner");
        var reviewer = await CreateUserAsync("submit-reviewer", RoleNames.Reviewer);
        var projectId = await CreateProjectAsync(owner.Client, "Reviewer validation");

        var noReviewers = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.BadRequest, noReviewers.StatusCode);
        var noReviewerPayload = await noReviewers.ReadJsonAsync();
        Assert.True(noReviewerPayload.GetProperty("error").GetProperty("details")
            .TryGetProperty("Reviewers", out _));

        Assert.Equal(HttpStatusCode.Created,
            (await AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Reviewer")).StatusCode);

        // The reviewer loses the global Reviewer role after assignment.
        await _factory.SetRolesAsync(reviewer.Email, RoleNames.Researcher);

        var lostRole = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.BadRequest, lostRole.StatusCode);
        Assert.Contains("global Reviewer",
            (await lostRole.ReadJsonAsync()).GetProperty("error").GetProperty("details")
                .GetProperty("Reviewers")[0].GetString());

        // The reviewer is inactive.
        await _factory.SetRolesAsync(reviewer.Email, RoleNames.Reviewer);
        await _factory.SetActiveAsync(reviewer.Email, false);

        var inactive = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.BadRequest, inactive.StatusCode);
        Assert.Contains("not active",
            (await inactive.ReadJsonAsync()).GetProperty("error").GetProperty("details")
                .GetProperty("Reviewers")[0].GetString());

        await _factory.SetActiveAsync(reviewer.Email, true);

        var submitted = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        Assert.Equal("UnderReview", (await submitted.ReadJsonAsync()).GetProperty("status").GetString());

        var reviews = await ListReviewsAsync(owner.Client, projectId);
        var review = Assert.Single(reviews);
        Assert.Equal(1, review.GetProperty("round").GetInt32());
        Assert.Equal("Pending", review.GetProperty("status").GetString());

        var duplicateSubmit = await owner.Client.PostAsync(
            $"/api/v1/projects/{projectId}/submit-for-review", null);
        Assert.Equal(HttpStatusCode.Conflict, duplicateSubmit.StatusCode);
    }

    [Fact]
    public async Task ReviewWorkflow_WithdrawRequestChangesAndResubmitRounds()
    {
        var owner = await CreateUserAsync("rounds-owner");
        var reviewerOne = await CreateUserAsync("rounds-rev1", RoleNames.Reviewer);
        var reviewerTwo = await CreateUserAsync("rounds-rev2", RoleNames.Reviewer);
        var projectId = await CreateProjectAsync(owner.Client, "Round management");

        await AddMemberAsync(owner.Client, projectId, reviewerOne.UserId, "Reviewer");
        await AddMemberAsync(owner.Client, projectId, reviewerTwo.UserId, "Reviewer");

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/withdraw-review", null)).StatusCode);

        var roundOneAfterWithdraw = await ListReviewsAsync(owner.Client, projectId, round: 1);
        Assert.Equal(2, roundOneAfterWithdraw.Length);
        Assert.All(roundOneAfterWithdraw, review =>
            Assert.Equal("Cancelled", review.GetProperty("status").GetString()));

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null)).StatusCode);

        var roundTwo = await ListReviewsAsync(owner.Client, projectId, round: 2);
        Assert.Equal(2, roundTwo.Length);
        Assert.All(roundTwo, review => Assert.Equal("Pending", review.GetProperty("status").GetString()));

        var reviewOneId = FindReviewId(roundTwo, reviewerOne.UserId);
        var reviewTwoId = FindReviewId(roundTwo, reviewerTwo.UserId);

        // A project Reviewer member sees only their own assignments.
        var ownReviews = await ListReviewsAsync(reviewerOne.Client, projectId);
        Assert.Equal(2, ownReviews.Length);
        Assert.All(ownReviews, review =>
            Assert.Equal(reviewerOne.UserId, review.GetProperty("reviewerUserId").GetGuid()));

        var requestChanges = await DecideAsync(
            reviewerOne.Client, projectId, reviewOneId, "RequestChanges", "Add data sources");
        Assert.Equal(HttpStatusCode.OK, requestChanges.StatusCode);
        Assert.Equal("ChangesRequested",
            (await requestChanges.ReadJsonAsync()).GetProperty("status").GetString());

        var afterChangeRequest = await ListReviewsAsync(owner.Client, projectId, round: 2);
        Assert.Equal("ChangesRequested", afterChangeRequest
            .Single(r => r.GetProperty("id").GetGuid() == reviewOneId)
            .GetProperty("status").GetString());
        Assert.Equal("Cancelled", afterChangeRequest
            .Single(r => r.GetProperty("id").GetGuid() == reviewTwoId)
            .GetProperty("status").GetString());

        // The owner edits the project after a change request.
        var edit = await owner.Client.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Round management",
            description = "Updated after change request",
            objectives = "Test the workflow",
            methodology = "Integration test"
        });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null)).StatusCode);

        var roundThree = await ListReviewsAsync(owner.Client, projectId, round: 3);
        Assert.Equal(2, roundThree.Length);
        var roundThreeOne = FindReviewId(roundThree, reviewerOne.UserId);
        var roundThreeTwo = FindReviewId(roundThree, reviewerTwo.UserId);

        Assert.Equal(HttpStatusCode.OK,
            (await DecideAsync(reviewerOne.Client, projectId, roundThreeOne, "Approve", "Looks good")).StatusCode);

        var stillReviewing = await owner.Client.GetAsync($"/api/v1/projects/{projectId}");
        Assert.Equal("UnderReview", (await stillReviewing.ReadJsonAsync()).GetProperty("status").GetString());

        var lastApproval = await DecideAsync(reviewerTwo.Client, projectId, roundThreeTwo, "Approve");
        Assert.Equal(HttpStatusCode.OK, lastApproval.StatusCode);

        var approved = await owner.Client.GetAsync($"/api/v1/projects/{projectId}");
        Assert.Equal("Approved", (await approved.ReadJsonAsync()).GetProperty("status").GetString());

        // The first round remains readable after later rounds.
        var oldRound = await ListReviewsAsync(owner.Client, projectId, round: 1);
        Assert.Equal(2, oldRound.Length);
        Assert.All(oldRound, review =>
            Assert.Equal("Cancelled", review.GetProperty("status").GetString()));

        Assert.Equal(HttpStatusCode.Conflict,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/withdraw-review", null)).StatusCode);
    }

    [Fact]
    public async Task ReviewDecision_SeparatesAdministratorAndReviewerPowers()
    {
        var owner = await CreateUserAsync("separation-owner");
        var reviewerOne = await CreateUserAsync("separation-rev1", RoleNames.Reviewer);
        var reviewerTwo = await CreateUserAsync("separation-rev2", RoleNames.Reviewer);
        var adminOnly = await CreateUserAsync("separation-admin", RoleNames.Administrator);
        var adminReviewer = await CreateUserAsync(
            "separation-admin-rev",
            RoleNames.Administrator,
            RoleNames.Reviewer);

        var projectId = await CreateProjectAsync(owner.Client, "Admin reviewer separation");

        await AddMemberAsync(owner.Client, projectId, reviewerOne.UserId, "Reviewer");
        await AddMemberAsync(owner.Client, projectId, reviewerTwo.UserId, "Reviewer");
        Assert.Equal(HttpStatusCode.Created,
            (await AddMemberAsync(owner.Client, projectId, adminReviewer.UserId, "Reviewer")).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null)).StatusCode);

        // Administrators keep management and read access.
        var adminReviewList = await ListReviewsAsync(adminOnly.Client, projectId);
        Assert.Equal(3, adminReviewList.Length);

        var reviewOfReviewerOne = FindReviewId(adminReviewList, reviewerOne.UserId);
        var reviewOfAdminReviewer = FindReviewId(adminReviewList, adminReviewer.UserId);

        // Administrator without the Reviewer role cannot decide.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await DecideAsync(adminOnly.Client, projectId, reviewOfReviewerOne, "Approve")).StatusCode);

        // Administrator with the Reviewer role cannot decide another reviewer's assignment.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await DecideAsync(adminReviewer.Client, projectId, reviewOfReviewerOne, "Approve")).StatusCode);

        // Independently assigned Administrator who also holds the Reviewer role can decide.
        var ownDecision = await DecideAsync(
            adminReviewer.Client, projectId, reviewOfAdminReviewer, "Approve", "Independent review");
        Assert.Equal(HttpStatusCode.OK, ownDecision.StatusCode);

        var project = await owner.Client.GetAsync($"/api/v1/projects/{projectId}");
        Assert.Equal("UnderReview", (await project.ReadJsonAsync()).GetProperty("status").GetString());

        // Administrator keeps system-level lifecycle power: withdraw the review.
        var withdraw = await adminOnly.Client.PostAsync(
            $"/api/v1/projects/{projectId}/withdraw-review", null);
        Assert.Equal(HttpStatusCode.OK, withdraw.StatusCode);
        Assert.Equal("Active", (await withdraw.ReadJsonAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Delete_SoftDeletesProjectAndPreservesAuditHistory()
    {
        var owner = await CreateUserAsync("delete-owner");
        var reviewer = await CreateUserAsync("delete-reviewer", RoleNames.Reviewer);
        var admin = await CreateUserAsync("delete-admin", RoleNames.Administrator);

        var projectId = await CreateProjectAsync(owner.Client, "Audit retention project");
        await AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Reviewer");

        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null)).StatusCode);
        var reviews = await ListReviewsAsync(owner.Client, projectId);
        var reviewId = FindReviewId(reviews, reviewer.UserId);
        Assert.Equal(HttpStatusCode.OK,
            (await DecideAsync(reviewer.Client, projectId, reviewId, "Approve", "Done")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await owner.Client.DeleteAsync($"/api/v1/projects/{projectId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await reviewer.Client.GetAsync($"/api/v1/projects/{projectId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.Client.GetAsync($"/api/v1/projects/{projectId}")).StatusCode);

        // Normal writes on a deleted project behave as not found.
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
            {
                name = "Deleted project edit"
            })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Viewer")).StatusCode);

        var ownerProjects = await owner.Client.GetAsync("/api/v1/projects?pageSize=100");
        Assert.DoesNotContain(
            (await ownerProjects.ReadJsonAsync()).GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == projectId);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.Client.GetAsync($"/api/v1/projects/{projectId}/activity?includeDeleted=true")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.Client.GetAsync($"/api/v1/projects/{projectId}/activity")).StatusCode);

        var activity = await admin.Client.GetAsync(
            $"/api/v1/projects/{projectId}/activity?includeDeleted=true&pageSize=100");
        Assert.Equal(HttpStatusCode.OK, activity.StatusCode);
        var activityItems = (await activity.ReadJsonAsync()).GetProperty("items").EnumerateArray().ToArray();
        var activityTypes = activityItems.Select(item => item.GetProperty("type").GetString()).ToArray();
        Assert.Contains("SubmittedForReview", activityTypes);
        Assert.Contains("ReviewApproved", activityTypes);
        Assert.Contains("ProjectDeleted", activityTypes);

        var deletedReviews = await ListReviewsAsync(
            admin.Client, projectId, includeDeleted: true);
        var deletedReview = Assert.Single(deletedReviews);
        Assert.Equal("Approved", deletedReview.GetProperty("status").GetString());

        var deletedList = await admin.Client.GetAsync("/api/v1/projects/deleted?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, deletedList.StatusCode);
        var deletedItem = (await deletedList.ReadJsonAsync()).GetProperty("items")
            .EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == projectId);
        Assert.Equal(owner.UserId, deletedItem.GetProperty("deletedByUserId").GetGuid());
        Assert.True(deletedItem.TryGetProperty("deletedAtUtc", out var deletedAt) &&
                    deletedAt.ValueKind != JsonValueKind.Null);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.Client.GetAsync("/api/v1/projects/deleted")).StatusCode);

        // The rows stay in PostgreSQL.
        using (var scope = _factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();

            Assert.True(await dbContext.ResearchProjects
                .IgnoreQueryFilters()
                .AnyAsync(project => project.Id == projectId && project.IsDeleted));
            Assert.True(await dbContext.ProjectMembers.AnyAsync(member => member.ProjectId == projectId));
            Assert.True(await dbContext.ProjectReviews.AnyAsync(review => review.ProjectId == projectId));
            Assert.True(await dbContext.ProjectActivities.AnyAsync(activity => activity.ProjectId == projectId));
        }

        // The owner can reuse the released name after soft delete.
        var reuse = await owner.Client.PostAsJsonAsync("/api/v1/projects", new
        {
            name = "Audit retention project",
            description = "New project with the old name"
        });
        Assert.Equal(HttpStatusCode.Created, reuse.StatusCode);
    }

    [Fact]
    public async Task Collaboration_AndActivityFollowMemberPermissions()
    {
        var owner = await CreateUserAsync("collab-owner");
        var collaborator = await CreateUserAsync("collab-editor");
        var viewer = await CreateUserAsync("collab-viewer");
        var outsider = await CreateUserAsync("collab-outsider");
        var reviewerNonMember = await CreateUserAsync("collab-reviewer", RoleNames.Reviewer);

        var projectId = await CreateProjectAsync(owner.Client, "Collaboration access");
        await AddMemberAsync(owner.Client, projectId, collaborator.UserId, "Collaborator");
        await AddMemberAsync(owner.Client, projectId, viewer.UserId, "Viewer");

        Assert.Equal(HttpStatusCode.OK,
            (await collaborator.Client.GetAsync($"/api/v1/projects/{projectId}")).StatusCode);

        var viewerList = await viewer.Client.GetAsync("/api/v1/projects?pageSize=100");
        Assert.Contains(
            (await viewerList.ReadJsonAsync()).GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == projectId);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.Client.GetAsync($"/api/v1/projects/{projectId}")).StatusCode);

        var collaboratorEdit = await collaborator.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}",
            new
            {
                name = "Collaboration access edited",
                description = "Edited by collaborator"
            });
        Assert.Equal(HttpStatusCode.OK, collaboratorEdit.StatusCode);

        // A collaborator edits content but cannot change lifecycle status.
        var collaboratorArchive = await collaborator.Client.PutAsJsonAsync(
            $"/api/v1/projects/{projectId}",
            new
            {
                name = "Collaboration access edited",
                description = "Edited by collaborator",
                status = "Archived"
            });
        Assert.Equal(HttpStatusCode.Forbidden, collaboratorArchive.StatusCode);

        var activity = await collaborator.Client.GetAsync(
            $"/api/v1/projects/{projectId}/activity?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, activity.StatusCode);
        var activityPayload = await activity.ReadJsonAsync();
        Assert.Contains(
            activityPayload.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("type").GetString() == "ProjectUpdated");

        Assert.Equal(HttpStatusCode.Forbidden,
            (await outsider.Client.GetAsync($"/api/v1/projects/{projectId}/activity")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await reviewerNonMember.Client.GetAsync($"/api/v1/projects/{projectId}/activity")).StatusCode);

        var ownerArchive = await owner.Client.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Collaboration access edited",
            description = "Edited by collaborator",
            status = "Archived"
        });
        Assert.Equal(HttpStatusCode.OK, ownerArchive.StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await collaborator.Client.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
            {
                name = "Edit archived project"
            })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict,
            (await AddMemberAsync(owner.Client, projectId, outsider.UserId, "Viewer")).StatusCode);
    }

    [Fact]
    public async Task ConcurrentSubmission_SerializesAndCreatesOneRound()
    {
        var owner = await CreateUserAsync("concurrent-owner");
        var reviewerOne = await CreateUserAsync("concurrent-rev1", RoleNames.Reviewer);
        var reviewerTwo = await CreateUserAsync("concurrent-rev2", RoleNames.Reviewer);
        var projectId = await CreateProjectAsync(owner.Client, "Concurrent submission");

        await AddMemberAsync(owner.Client, projectId, reviewerOne.UserId, "Reviewer");
        await AddMemberAsync(owner.Client, projectId, reviewerTwo.UserId, "Reviewer");

        var session = await _client.LoginAsync(owner.Email);
        using var firstClient = _factory.CreateClient().WithToken(session.AccessToken);
        using var secondClient = _factory.CreateClient().WithToken(session.AccessToken);

        var responses = await Task.WhenAll(
            firstClient.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null),
            secondClient.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null));

        var statuses = responses.Select(response => response.StatusCode).OrderBy(code => code).ToArray();
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses);

        var reviews = await ListReviewsAsync(owner.Client, projectId);
        Assert.Equal(2, reviews.Length);
        Assert.All(reviews, review =>
        {
            Assert.Equal(1, review.GetProperty("round").GetInt32());
            Assert.Equal("Pending", review.GetProperty("status").GetString());
        });
        Assert.Equal(2, reviews.Select(review => review.GetProperty("reviewerUserId").GetGuid()).Distinct().Count());
    }

    [Fact]
    public async Task MembershipChangeAndSubmissionRace_RemainsConsistent()
    {
        var owner = await CreateUserAsync("race-owner");
        var reviewerOne = await CreateUserAsync("race-rev1", RoleNames.Reviewer);
        var reviewerTwo = await CreateUserAsync("race-rev2", RoleNames.Reviewer);
        var projectId = await CreateProjectAsync(owner.Client, "Membership submission race");

        await AddMemberAsync(owner.Client, projectId, reviewerOne.UserId, "Reviewer");
        await AddMemberAsync(owner.Client, projectId, reviewerTwo.UserId, "Reviewer");

        var session = await _client.LoginAsync(owner.Email);
        using var submitClient = _factory.CreateClient().WithToken(session.AccessToken);
        using var removeClient = _factory.CreateClient().WithToken(session.AccessToken);

        var submitTask = submitClient.PostAsync(
            $"/api/v1/projects/{projectId}/submit-for-review", null);
        var removeTask = removeClient.DeleteAsync(
            $"/api/v1/projects/{projectId}/members/{reviewerTwo.UserId}");

        await Task.WhenAll(submitTask, removeTask);

        var submitResponse = await submitTask;
        var removeResponse = await removeTask;

        Assert.Equal(HttpStatusCode.OK, submitResponse.StatusCode);

        var reviews = await ListReviewsAsync(owner.Client, projectId);

        if (removeResponse.StatusCode == HttpStatusCode.NoContent)
        {
            // Removal happened first. The removed reviewer got no assignment.
            var review = Assert.Single(reviews);
            Assert.Equal(reviewerOne.UserId, review.GetProperty("reviewerUserId").GetGuid());
        }
        else
        {
            // Submission happened first. The pending assignment blocks removal.
            Assert.Equal(HttpStatusCode.Conflict, removeResponse.StatusCode);
            Assert.Equal(2, reviews.Length);
            Assert.All(reviews, review =>
                Assert.Equal("Pending", review.GetProperty("status").GetString()));
        }
    }

    [Fact]
    public async Task MyReviews_AndReviewerPolicy()
    {
        var owner = await CreateUserAsync("myreviews-owner");
        var reviewer = await CreateUserAsync("myreviews-reviewer", RoleNames.Reviewer);
        var researcher = await CreateUserAsync("myreviews-researcher");
        var adminOnly = await CreateUserAsync("myreviews-admin", RoleNames.Administrator);

        var projectId = await CreateProjectAsync(owner.Client, "My reviews project");
        await AddMemberAsync(owner.Client, projectId, reviewer.UserId, "Reviewer");
        Assert.Equal(HttpStatusCode.OK,
            (await owner.Client.PostAsync($"/api/v1/projects/{projectId}/submit-for-review", null)).StatusCode);

        var mine = await reviewer.Client.GetAsync("/api/v1/reviews/mine?status=Pending");
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        var minePayload = await mine.ReadJsonAsync();
        var assignment = Assert.Single(minePayload.GetProperty("items").EnumerateArray());
        Assert.Equal(projectId, assignment.GetProperty("projectId").GetGuid());
        Assert.Equal("My reviews project", assignment.GetProperty("projectName").GetString());
        Assert.Equal(reviewer.UserId, assignment.GetProperty("reviewerUserId").GetGuid());
        Assert.Equal(1, assignment.GetProperty("round").GetInt32());

        Assert.Equal(HttpStatusCode.Forbidden,
            (await researcher.Client.GetAsync("/api/v1/reviews/mine")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.Client.GetAsync("/api/v1/reviews/mine")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await adminOnly.Client.GetAsync("/api/v1/reviews/mine")).StatusCode);
    }
}
