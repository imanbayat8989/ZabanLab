using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Infrastructure.Persistence;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Endpoints;

[Collection(PostgresCollection.Name)]
public sealed class AuthEndpointTests
{
    private readonly PostgresApiFactory _factory;
    private readonly HttpClient _client;

    public AuthEndpointTests(PostgresApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Register_ReturnsCreatedProfileWithResearcherRole()
    {
        var email = ApiTestClient.UniqueEmail("register");

        var response = await _client.RegisterAsync(email, "Persian NLP student");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payload = await response.ReadJsonAsync();

        Assert.Equal(email, payload.GetProperty("email").GetString());
        Assert.Equal("Persian NLP student", payload.GetProperty("displayName").GetString());
        Assert.True(payload.GetProperty("isActive").GetBoolean());
        Assert.Equal("Researcher", payload.GetProperty("roles")[0].GetString());
        Assert.False(payload.TryGetProperty("passwordHash", out _));
        Assert.False(payload.TryGetProperty("securityStamp", out _));
        Assert.False(payload.TryGetProperty("concurrencyStamp", out _));

        Assert.NotNull(response.Headers.Location);
    }

    [Fact]
    public async Task Register_DuplicateEmailReturnsConflict()
    {
        var email = ApiTestClient.UniqueEmail("duplicate");

        var first = await _client.RegisterAsync(email);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await _client.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        var payload = await second.ReadJsonAsync();
        Assert.Equal("resource.conflict", payload.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Register_WeakPasswordReturnsValidationProblem()
    {
        var response = await _client.RegisterAsync(
            ApiTestClient.UniqueEmail("weak"),
            password: "short");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        Assert.Equal("validation.failed", payload.GetProperty("error").GetProperty("code").GetString());
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("Password", out _));
    }

    [Fact]
    public async Task Register_CannotAssignAdministratorThroughRequestBody()
    {
        var email = ApiTestClient.UniqueEmail("escalate");

        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            password = ApiTestClient.Password,
            displayName = "Escalation attempt",
            roles = new[] { "Administrator" }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        var roles = payload.GetProperty("roles").EnumerateArray().Select(role => role.GetString()).ToArray();

        Assert.Equal("Researcher", Assert.Single(roles));
    }

    [Fact]
    public async Task Login_ReturnsTokenPairAndProfile()
    {
        var email = ApiTestClient.UniqueEmail("login");
        await _client.RegisterAsync(email);

        var session = await _client.LoginAsync(email);

        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(session.RefreshToken));
        Assert.Contains("Researcher", session.Roles);
        Assert.NotEqual(Guid.Empty, session.UserId);
    }

    [Fact]
    public async Task Login_WrongPasswordReturnsGenericUnauthorized()
    {
        var email = ApiTestClient.UniqueEmail("wrong-password");
        await _client.RegisterAsync(email);

        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email,
            password = "Wrong!Password123"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        var message = payload.GetProperty("error").GetProperty("message").GetString();

        Assert.Equal("The email or password is incorrect.", message);
        Assert.DoesNotContain("not found", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_UnknownEmailReturnsTheSameMessage()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = ApiTestClient.UniqueEmail("ghost"),
            password = ApiTestClient.Password
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        Assert.Equal(
            "The email or password is incorrect.",
            payload.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task Me_WithoutTokenReturnsJsonUnauthorized()
    {
        var response = await _client.GetAsync("/api/v1/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        Assert.Equal("auth.unauthorized", payload.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Me_WithTokenReturnsOwnProfile()
    {
        var email = ApiTestClient.UniqueEmail("me");
        await _client.RegisterAsync(email);
        var session = await _client.LoginAsync(email);

        using var authenticated = _factory.CreateClient().WithToken(session.AccessToken);
        var response = await authenticated.GetAsync("/api/v1/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        Assert.Equal(email, payload.GetProperty("email").GetString());
        Assert.Equal(session.UserId, payload.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Refresh_RotatesTokenAndOldTokenStopsWorking()
    {
        var email = ApiTestClient.UniqueEmail("refresh");
        await _client.RegisterAsync(email);
        var session = await _client.LoginAsync(email);

        var rotated = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = session.RefreshToken
        });

        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);

        var payload = await rotated.ReadJsonAsync();
        var newRefreshToken = payload.GetProperty("refreshToken").GetString();

        Assert.NotEqual(session.RefreshToken, newRefreshToken);

        var reuse = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = session.RefreshToken
        });

        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        // Reuse revokes the whole family, so the newest token is dead as well.
        var afterReuse = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = newRefreshToken
        });

        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
    }

    [Fact]
    public async Task Refresh_StoresOnlyHashesInTheDatabase()
    {
        var email = ApiTestClient.UniqueEmail("hashing");
        var userId = await _client.RegisterAndGetIdAsync(email);
        var session = await _client.LoginAsync(email);

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();

        var stored = await dbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.UserId == userId)
            .ToListAsync();

        Assert.NotEmpty(stored);
        Assert.All(stored, token => Assert.Equal(64, token.TokenHash.Length));
        Assert.DoesNotContain(stored, token => token.TokenHash == session.RefreshToken);
        Assert.All(stored, token => Assert.True(token.ExpiresAtUtc > token.CreatedAtUtc));
    }

    [Fact]
    public async Task Logout_RevokesTheRefreshToken()
    {
        var email = ApiTestClient.UniqueEmail("logout");
        await _client.RegisterAsync(email);
        var session = await _client.LoginAsync(email);

        using var authenticated = _factory.CreateClient().WithToken(session.AccessToken);

        var logout = await authenticated.PostAsJsonAsync("/api/v1/auth/logout", new
        {
            refreshToken = session.RefreshToken
        });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var refreshAfterLogout = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = session.RefreshToken
        });

        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLogout.StatusCode);
    }

    [Fact]
    public async Task Logout_RequiresAuthentication()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/logout", new { refreshToken = "whatever" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_CannotRevokeTheTokenOfAnotherUser()
    {
        var ownerEmail = ApiTestClient.UniqueEmail("logout-owner");
        await _client.RegisterAsync(ownerEmail);
        var ownerSession = await _client.LoginAsync(ownerEmail);

        var otherEmail = ApiTestClient.UniqueEmail("logout-other");
        await _client.RegisterAsync(otherEmail);
        var otherSession = await _client.LoginAsync(otherEmail);

        using var other = _factory.CreateClient().WithToken(otherSession.AccessToken);

        var logout = await other.PostAsJsonAsync("/api/v1/auth/logout", new
        {
            refreshToken = ownerSession.RefreshToken
        });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var refresh = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = ownerSession.RefreshToken
        });

        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    [Fact]
    public async Task Register_RejectsMalformedEmail()
    {
        var response = await _client.RegisterAsync("not-an-email");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.ReadJsonAsync();
        Assert.True(payload.GetProperty("error").GetProperty("details").TryGetProperty("Email", out _));
    }

    [Fact]
    public async Task Login_MissingPasswordReturnsValidationProblem()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = ApiTestClient.UniqueEmail("missing-password"),
            password = ""
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
