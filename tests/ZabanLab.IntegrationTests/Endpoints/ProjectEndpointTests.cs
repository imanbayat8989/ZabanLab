using System.Net;
using System.Net.Http.Json;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

[Collection(PostgresCollection.Name)]
public sealed class ProjectEndpointTests
{
    private readonly PostgresApiFactory _factory;
    private readonly HttpClient _client;

    public ProjectEndpointTests(PostgresApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<HttpClient> CreateUserClientAsync(string prefix, string? role = null)
    {
        var email = ApiTestClient.UniqueEmail(prefix);
        await _client.RegisterAsync(email);

        // Replace the roles, so a reviewer is only a reviewer and not a researcher as well.
        if (role is not null)
        {
            await _factory.SetRolesAsync(email, role);
        }

        var session = await _client.LoginAsync(email);

        return _factory.CreateClient().WithToken(session.AccessToken);
    }

    private static Task<HttpResponseMessage> CreateProjectAsync(
        HttpClient client,
        string name,
        string? description = null) =>
        client.PostAsJsonAsync("/api/v1/projects", new
        {
            name,
            description,
            objectives = "Measure toxicity in Persian tweets",
            methodology = "Annotated corpus"
        });

    [Fact]
    public async Task Researcher_CreatesProject()
    {
        using var researcher = await CreateUserClientAsync("project-create");

        var response = await CreateProjectAsync(researcher, "Persian hate speech");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payload = await response.ReadJsonAsync();

        Assert.Equal("Persian hate speech", payload.GetProperty("name").GetString());
        Assert.Equal("Draft", payload.GetProperty("status").GetString());
        Assert.Equal(
            "Measure toxicity in Persian tweets",
            payload.GetProperty("objectives").GetString());
        Assert.NotEqual(Guid.Empty, payload.GetProperty("ownerId").GetGuid());
        Assert.NotNull(response.Headers.Location);
    }

    [Fact]
    public async Task Create_WithoutTokenReturnsUnauthorized()
    {
        var response = await CreateProjectAsync(_client, "Anonymous project");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Create_DuplicateNameForSameOwnerReturnsConflict()
    {
        using var researcher = await CreateUserClientAsync("project-duplicate");

        await CreateProjectAsync(researcher, "Duplicate name");
        var second = await CreateProjectAsync(researcher, "duplicate name");

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Create_InvalidPayloadReturnsValidationProblem()
    {
        using var researcher = await CreateUserClientAsync("project-invalid");

        var response = await researcher.PostAsJsonAsync("/api/v1/projects", new
        {
            name = "",
            description = new string('a', 2001)
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        var details = payload.GetProperty("error").GetProperty("details");

        Assert.True(details.TryGetProperty("Name", out _));
        Assert.True(details.TryGetProperty("Description", out _));
    }

    [Fact]
    public async Task List_ReturnsOnlyOwnProjectsForResearcher()
    {
        using var first = await CreateUserClientAsync("project-owner-a");
        using var second = await CreateUserClientAsync("project-owner-b");

        await CreateProjectAsync(first, "Owner A project");
        await CreateProjectAsync(second, "Owner B project");

        var response = await first.GetAsync("/api/v1/projects?pageSize=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        var items = payload.GetProperty("items").EnumerateArray().ToArray();

        Assert.Single(items);
        Assert.Equal("Owner A project", items[0].GetProperty("name").GetString());
        Assert.Equal(1, payload.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task List_SupportsPaginationFilterSearchAndSort()
    {
        using var researcher = await CreateUserClientAsync("project-query");

        await CreateProjectAsync(researcher, "Zeta toxicity study");
        await CreateProjectAsync(researcher, "Alpha sentiment study");
        await CreateProjectAsync(researcher, "Beta review study");

        var created = await researcher.GetAsync("/api/v1/projects?pageSize=100&sortBy=name&sortDirection=asc");
        var createdPayload = await created.ReadJsonAsync();
        var names = createdPayload.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString() ?? string.Empty).ToArray();

        Assert.Equal(
            ["Alpha sentiment study", "Beta review study", "Zeta toxicity study"],
            names);

        var paged = await researcher.GetAsync("/api/v1/projects?page=2&pageSize=2");
        var pagedPayload = await paged.ReadJsonAsync();

        Assert.Equal(3, pagedPayload.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, pagedPayload.GetProperty("page").GetInt32());
        Assert.Single(pagedPayload.GetProperty("items").EnumerateArray());

        var searched = await researcher.GetAsync("/api/v1/projects?search=toxicity");
        var searchedPayload = await searched.ReadJsonAsync();

        Assert.Single(searchedPayload.GetProperty("items").EnumerateArray());
        Assert.Equal("Zeta toxicity study",
            searchedPayload.GetProperty("items")[0].GetProperty("name").GetString());

        var active = await researcher.GetAsync("/api/v1/projects?status=Active");
        var activePayload = await active.ReadJsonAsync();

        Assert.Equal(0, activePayload.GetProperty("totalCount").GetInt32());

        var invalidSort = await researcher.GetAsync("/api/v1/projects?sortBy=password");
        Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);
    }

    [Fact]
    public async Task GetById_OtherResearcherIsForbidden()
    {
        using var owner = await CreateUserClientAsync("project-owner");
        using var stranger = await CreateUserClientAsync("project-stranger");

        var created = await CreateProjectAsync(owner, "Private project");
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var response = await stranger.GetAsync($"/api/v1/projects/{projectId}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var ownResponse = await owner.GetAsync($"/api/v1/projects/{projectId}");
        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
    }

    [Fact]
    public async Task Update_OwnerChangesContentAndStatus()
    {
        using var owner = await CreateUserClientAsync("project-update");

        var created = await CreateProjectAsync(owner, "Before update");
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var response = await owner.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "After update",
            description = "Updated description",
            objectives = "New objectives",
            methodology = "New methodology",
            status = "Active"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.ReadJsonAsync();

        Assert.Equal("After update", payload.GetProperty("name").GetString());
        Assert.Equal("New objectives", payload.GetProperty("objectives").GetString());
        Assert.Equal("Active", payload.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Update_OtherResearcherIsForbidden()
    {
        using var owner = await CreateUserClientAsync("project-update-owner");
        using var stranger = await CreateUserClientAsync("project-update-stranger");

        var created = await CreateProjectAsync(owner, "Protected project");
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var response = await stranger.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Hijacked",
            status = "Active"
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var unchanged = await owner.GetAsync($"/api/v1/projects/{projectId}");
        Assert.Equal("Protected project", (await unchanged.ReadJsonAsync()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Delete_OwnerRemovesProjectAndOthersCannot()
    {
        using var owner = await CreateUserClientAsync("project-delete");
        using var stranger = await CreateUserClientAsync("project-delete-stranger");

        var created = await CreateProjectAsync(owner, "To be deleted");
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var forbidden = await stranger.DeleteAsync($"/api/v1/projects/{projectId}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var deleted = await owner.DeleteAsync($"/api/v1/projects/{projectId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var gone = await owner.GetAsync($"/api/v1/projects/{projectId}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Administrator_SeesAndUpdatesEveryProject()
    {
        using var owner = await CreateUserClientAsync("project-admin-owner");
        var adminEmail = ApiTestClient.UniqueEmail("project-admin");
        await _client.RegisterAsync(adminEmail);
        await _factory.MakeAdministratorAsync(adminEmail);

        var created = await CreateProjectAsync(owner, "Owned by a researcher");
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var adminSession = await _client.LoginAsync(adminEmail);
        using var admin = _factory.CreateClient().WithToken(adminSession.AccessToken);

        var list = await admin.GetAsync("/api/v1/projects?pageSize=100");
        var listPayload = await list.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains(
            listPayload.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == projectId);

        var update = await admin.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Curated by an administrator",
            status = "Active"
        });

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("Curated by an administrator",
            (await update.ReadJsonAsync()).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Reviewer_ReadsEveryProjectButCannotChangeThem()
    {
        using var owner = await CreateUserClientAsync("project-review-owner");
        using var reviewer = await CreateUserClientAsync("project-reviewer", RoleNames.Reviewer);

        var created = await CreateProjectAsync(owner, "Research for review");
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var list = await reviewer.GetAsync("/api/v1/projects?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var payload = await list.ReadJsonAsync();
        Assert.Contains(
            payload.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == projectId);

        var read = await reviewer.GetAsync($"/api/v1/projects/{projectId}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var create = await CreateProjectAsync(reviewer, "Reviewer project");
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        var update = await reviewer.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Reviewer edit",
            status = "Active"
        });

        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
    }

    [Fact]
    public async Task Update_ArchivedProjectReturnsConflict()
    {
        using var owner = await CreateUserClientAsync("project-archive");

        var created = await CreateProjectAsync(owner, "Archived project");
        var projectId = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var archived = await owner.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Archived project",
            status = "Archived"
        });

        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);

        var update = await owner.PutAsJsonAsync($"/api/v1/projects/{projectId}", new
        {
            name = "Try to change an archive",
            status = "Active"
        });

        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
    }
}
