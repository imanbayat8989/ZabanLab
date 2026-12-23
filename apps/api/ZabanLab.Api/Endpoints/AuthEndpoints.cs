using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Identity;
using ZabanLab.Application.Modules.Identity.GetCurrentUser;
using ZabanLab.Application.Modules.Identity.Login;
using ZabanLab.Application.Modules.Identity.Logout;
using ZabanLab.Application.Modules.Identity.RefreshToken;
using ZabanLab.Application.Modules.Identity.RegisterUser;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Registration, login, refresh-token rotation, logout and the current profile.
/// Endpoints stay thin: they build a command, dispatch it and map the result to HTTP.
/// </summary>
public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder group)
    {
        var auth = group.MapGroup("/auth").WithTags("Auth");

        auth.MapPost("/register", async (
                RegisterRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(
                    new RegisterUserCommand(request.Email, request.Password, request.DisplayName),
                    cancellationToken);

                return Results.Created($"/api/v1/users/{profile.Id}", profile);
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Authentication)
            .WithName("RegisterUser")
            .WithSummary("Registers a public user account.")
            .WithDescription(
                "Creates an account with the Researcher role. Public registration can never assign " +
                "Administrator or Reviewer. Returns the public profile, never Identity internals.")
            .Produces<UserProfileDto>(StatusCodes.Status201Created)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiResponse>(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/login", async (
                LoginRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new LoginCommand(request.Email, request.Password),
                    cancellationToken);

                return Results.Ok(result);
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Authentication)
            .WithName("Login")
            .WithSummary("Authenticates a user and returns a token pair.")
            .WithDescription(
                "Returns a JWT access token and a refresh token. A wrong password, a locked account " +
                "and an unknown email all return the same 401 response.")
            .Produces<AuthResultDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/refresh", async (
                RefreshRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new RefreshTokenCommand(request.RefreshToken),
                    cancellationToken);

                return Results.Ok(result);
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Authentication)
            .WithName("RefreshToken")
            .WithSummary("Rotates a refresh token.")
            .WithDescription(
                "Revokes the presented refresh token and returns a new token pair. A revoked token " +
                "that is presented again revokes every session of that user.")
            .Produces<AuthResultDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/logout", async (
                LogoutRequest? request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                await sender.SendAsync(new LogoutCommand(request?.RefreshToken), cancellationToken);

                return Results.NoContent();
            })
            .RequireAuthorization()
            .WithName("Logout")
            .WithSummary("Revokes the refresh token of the current session.")
            .WithDescription("Always returns 204, whether or not the token was valid.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized);

        auth.MapGet("/me", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(new GetCurrentUserQuery(), cancellationToken);

                return Results.Ok(profile);
            })
            .RequireAuthorization()
            .WithName("GetCurrentUser")
            .WithSummary("Returns the profile of the authenticated caller.")
            .Produces<UserProfileDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized);

        return group;
    }
}

/// <summary>Body of <c>POST /api/v1/auth/register</c>.</summary>
public sealed record RegisterRequest(string Email, string Password, string DisplayName);

/// <summary>Body of <c>POST /api/v1/auth/login</c>.</summary>
public sealed record LoginRequest(string Email, string Password);

/// <summary>Body of <c>POST /api/v1/auth/refresh</c>.</summary>
public sealed record RefreshRequest(string RefreshToken);

/// <summary>Body of <c>POST /api/v1/auth/logout</c>.</summary>
public sealed record LogoutRequest(string? RefreshToken);
