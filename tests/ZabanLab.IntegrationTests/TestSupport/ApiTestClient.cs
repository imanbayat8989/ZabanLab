using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.IntegrationTests.TestSupport;

/// <summary>
/// Small helpers for HTTP tests: unique accounts, registration, login and role setup.
/// </summary>
internal static class ApiTestClient
{
    public const string Password = "Str0ng!Password123";

    public static string UniqueEmail(string prefix) => $"{prefix}.{Guid.NewGuid():N}@example.org";

    public static Task<HttpResponseMessage> RegisterAsync(
        this HttpClient client,
        string email,
        string displayName = "Test User",
        string password = Password) =>
        client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new { email, password, displayName });

    public static async Task<AuthSession> LoginAsync(this HttpClient client, string email, string password = Password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        return new AuthSession(
            payload.GetProperty("accessToken").GetString()!,
            payload.GetProperty("refreshToken").GetString()!,
            payload.GetProperty("user").GetProperty("id").GetGuid(),
            payload.GetProperty("user").GetProperty("roles")
                .EnumerateArray().Select(role => role.GetString()!).ToArray());
    }

    public static HttpClient WithToken(this HttpClient client, string accessToken)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public static async Task<Guid> RegisterAndGetIdAsync(this HttpClient client, string email)
    {
        var response = await client.RegisterAsync(email);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        return payload.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Promotes an existing account, the same way the documented <c>--promote-admin</c> command
    /// does. No default administrator exists in the database.
    /// </summary>
    public static async Task MakeAdministratorAsync(this PostgresApiFactory factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email)
            ?? throw new InvalidOperationException($"Account {email} does not exist.");

        var result = await userManager.AddToRoleAsync(user, RoleNames.Administrator);

        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                string.Join("; ", result.Errors.Select(error => error.Description)));
        }
    }

    public static async Task AddRoleAsync(this PostgresApiFactory factory, string email, string role)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email)
            ?? throw new InvalidOperationException($"Account {email} does not exist.");

        var result = await userManager.AddToRoleAsync(user, role);

        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                string.Join("; ", result.Errors.Select(error => error.Description)));
        }
    }

    /// <summary>
    /// Replaces the roles of an account, so a test can build a user who is only a reviewer.
    /// </summary>
    public static async Task SetRolesAsync(this PostgresApiFactory factory, string email, params string[] roles)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email)
            ?? throw new InvalidOperationException($"Account {email} does not exist.");

        var current = await userManager.GetRolesAsync(user);

        if (current.Count > 0)
        {
            var removed = await userManager.RemoveFromRolesAsync(user, current);

            if (!removed.Succeeded)
            {
                throw new InvalidOperationException(
                    string.Join("; ", removed.Errors.Select(error => error.Description)));
            }
        }

        var added = await userManager.AddToRolesAsync(user, roles);

        if (!added.Succeeded)
        {
            throw new InvalidOperationException(
                string.Join("; ", added.Errors.Select(error => error.Description)));
        }
    }

    public static async Task SetActiveAsync(this PostgresApiFactory factory, string email, bool isActive)
    {
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email)
            ?? throw new InvalidOperationException($"Account {email} does not exist.");

        user.IsActive = isActive;
        var result = await userManager.UpdateAsync(user);

        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                string.Join("; ", result.Errors.Select(error => error.Description)));
        }
    }

    public static async Task<JsonElement> ReadJsonAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();
}

internal sealed record AuthSession(
    string AccessToken,
    string RefreshToken,
    Guid UserId,
    IReadOnlyList<string> Roles);
