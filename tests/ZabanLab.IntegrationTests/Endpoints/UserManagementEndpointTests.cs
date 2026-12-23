using System.Net;
using System.Net.Http.Json;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

[Collection(PostgresCollection.Name)]
public sealed class UserManagementEndpointTests
{
    private readonly PostgresApiFactory _factory;
    private readonly HttpClient _client;

    public UserManagementEndpointTests(PostgresApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<(HttpClient Client, string Email)> CreateAdministratorAsync()
    {
        var email = ApiTestClient.UniqueEmail("admin");
        await _client.RegisterAsync(email);
        await _factory.MakeAdministratorAsync(email);

        var session = await _client.LoginAsync(email);

        return (_factory.CreateClient().WithToken(session.AccessToken), email);
    }

    private async Task<(HttpClient Client, string Email, Guid Id)> CreateResearcherAsync()
    {
        var email = ApiTestClient.UniqueEmail("researcher");
        var id = await _client.RegisterAndGetIdAsync(email);
        var session = await _client.LoginAsync(email);

        return (_factory.CreateClient().WithToken(session.AccessToken), email, id);
    }

    [Fact]
    public async Task ListUsers_ResearcherGetsForbidden()
    {
        var (researcher, _, _) = await CreateResearcherAsync();

        var response = await researcher.GetAsync("/api/v1/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        Assert.Equal("auth.forbidden", payload.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task ListUsers_AdministratorGetsPagedResult()
    {
        var (admin, _) = await CreateAdministratorAsync();
        await CreateResearcherAsync();

        var response = await admin.GetAsync("/api/v1/users?page=1&pageSize=10");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.ReadJsonAsync();

        Assert.True(payload.GetProperty("totalCount").GetInt32() >= 2);
        Assert.True(payload.GetProperty("items").GetArrayLength() <= 10);
        Assert.DoesNotContain("passwordHash", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GetUserById_OtherResearcherGetsForbiddenAndAdminIsAllowed()
    {
        var (admin, _) = await CreateAdministratorAsync();
        var (researcher, _, researcherId) = await CreateResearcherAsync();
        var (other, _, otherId) = await CreateResearcherAsync();

        var forbidden = await other.GetAsync($"/api/v1/users/{researcherId}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var allowed = await admin.GetAsync($"/api/v1/users/{researcherId}");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        var own = await researcher.GetAsync($"/api/v1/users/{researcherId}");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);

        var missing = await admin.GetAsync($"/api/v1/users/{otherId}");
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
    }

    [Fact]
    public async Task MyProfile_CanBeUpdated()
    {
        var (researcher, email, _) = await CreateResearcherAsync();

        var response = await researcher.PutAsJsonAsync("/api/v1/users/me", new
        {
            displayName = "Renamed researcher"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        Assert.Equal("Renamed researcher", payload.GetProperty("displayName").GetString());
        Assert.Equal(email, payload.GetProperty("email").GetString());

        var invalid = await researcher.PutAsJsonAsync("/api/v1/users/me", new { displayName = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task ChangeRoles_AdministratorPromotesResearcher()
    {
        var (admin, _) = await CreateAdministratorAsync();
        var (_, _, researcherId) = await CreateResearcherAsync();

        var response = await admin.PutAsJsonAsync($"/api/v1/users/{researcherId}/roles", new
        {
            roles = new[] { "Researcher", "Reviewer" }
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        var roles = payload.GetProperty("roles").EnumerateArray().Select(role => role.GetString()).ToArray();

        Assert.Contains(RoleNames.Researcher, roles);
        Assert.Contains(RoleNames.Reviewer, roles);
    }

    [Fact]
    public async Task ChangeRoles_ResearcherCannotPromoteThemselves()
    {
        var (researcher, _, researcherId) = await CreateResearcherAsync();

        var response = await researcher.PutAsJsonAsync($"/api/v1/users/{researcherId}/roles", new
        {
            roles = new[] { RoleNames.Administrator }
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ChangeRoles_AdministratorCannotChangeOwnRoles()
    {
        var (admin, adminEmail) = await CreateAdministratorAsync();
        var session = await _client.LoginAsync(adminEmail);

        var response = await admin.PutAsJsonAsync($"/api/v1/users/{session.UserId}/roles", new
        {
            roles = new[] { "Researcher" }
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ChangeRoles_RejectsUnknownRole()
    {
        var (admin, _) = await CreateAdministratorAsync();
        var (_, _, researcherId) = await CreateResearcherAsync();

        var response = await admin.PutAsJsonAsync($"/api/v1/users/{researcherId}/roles", new
        {
            roles = new[] { "SuperUser" }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Deactivate_ThenLoginFailsAndReactivateRestoresAccess()
    {
        var (admin, _) = await CreateAdministratorAsync();
        var (_, email, researcherId) = await CreateResearcherAsync();

        var deactivate = await admin.PostAsync($"/api/v1/users/{researcherId}/deactivate", null);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.False((await deactivate.ReadJsonAsync()).GetProperty("isActive").GetBoolean());

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = ApiTestClient.Password
        });

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);

        var reactivate = await admin.PostAsync($"/api/v1/users/{researcherId}/activate", null);
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);

        var loginAgain = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = ApiTestClient.Password
        });

        Assert.Equal(HttpStatusCode.OK, loginAgain.StatusCode);
    }

    [Fact]
    public async Task Deactivate_AdministratorCannotDeactivateSelf()
    {
        var (admin, adminEmail) = await CreateAdministratorAsync();
        var session = await _client.LoginAsync(adminEmail);

        var response = await admin.PostAsync($"/api/v1/users/{session.UserId}/deactivate", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task UserEndpoints_RequireAuthentication()
    {
        var listResponse = await _client.GetAsync("/api/v1/users");
        var meResponse = await _client.GetAsync("/api/v1/users/me");

        Assert.Equal(HttpStatusCode.Unauthorized, listResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, meResponse.StatusCode);
    }
}
