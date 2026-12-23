using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Identity;
using ZabanLab.Application.Modules.Identity.ChangeUserRoles;
using ZabanLab.Application.Modules.Identity.ChangeUserStatus;
using ZabanLab.Application.Modules.Identity.GetCurrentUser;
using ZabanLab.Application.Modules.Identity.GetUserById;
using ZabanLab.Application.Modules.Identity.ListUsers;
using ZabanLab.Application.Modules.Identity.UpdateProfile;
using ZabanLab.Infrastructure;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Api.Endpoints;

/// <summary>
/// User management. Listing and role changes are administrator-only; a user can read and
/// update their own profile.
/// </summary>
public static class UserEndpoints
{
    public static RouteGroupBuilder MapUserEndpoints(this RouteGroupBuilder group)
    {
        var users = group.MapGroup("/users").WithTags("Users");

        users.MapGet("/me", async (ISender sender, CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(new GetCurrentUserQuery(), cancellationToken);

                return Results.Ok(profile);
            })
            .RequireAuthorization()
            .WithName("GetMyProfile")
            .WithSummary("Returns the profile of the authenticated caller.")
            .Produces<UserProfileDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized);

        users.MapPut("/me", async (
                UpdateProfileRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(
                    new UpdateProfileCommand(request.DisplayName),
                    cancellationToken);

                return Results.Ok(profile);
            })
            .RequireAuthorization()
            .WithName("UpdateMyProfile")
            .WithSummary("Updates the display name of the authenticated caller.")
            .Produces<UserProfileDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized);

        users.MapGet("/", async (
                int? page,
                int? pageSize,
                string? search,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var result = await sender.SendAsync(
                    new ListUsersQuery(page ?? 1, pageSize ?? 20, search),
                    cancellationToken);

                return Results.Ok(result);
            })
            .RequireAuthorization(AuthorizationPolicies.AdministratorOnly)
            .WithName("ListUsers")
            .WithSummary("Lists user accounts with pagination.")
            .WithDescription("Administrators only. Researchers and reviewers receive 403.")
            .Produces<PagedResult<UserProfileDto>>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden);

        users.MapGet("/{id:guid}", async (
                Guid id,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(new GetUserByIdQuery(id), cancellationToken);

                return Results.Ok(profile);
            })
            .RequireAuthorization()
            .WithName("GetUserById")
            .WithSummary("Returns one user account.")
            .WithDescription("An administrator can read any account. A user can read their own account.")
            .Produces<UserProfileDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        users.MapPost("/{id:guid}/activate", async (
                Guid id,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(
                    new ChangeUserStatusCommand(id, IsActive: true),
                    cancellationToken);

                return Results.Ok(profile);
            })
            .RequireAuthorization(AuthorizationPolicies.AdministratorOnly)
            .WithName("ActivateUser")
            .WithSummary("Reactivates a user account.")
            .WithDescription("Administrators only. An administrator cannot change their own account.")
            .Produces<UserProfileDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        users.MapPost("/{id:guid}/deactivate", async (
                Guid id,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(
                    new ChangeUserStatusCommand(id, IsActive: false),
                    cancellationToken);

                return Results.Ok(profile);
            })
            .RequireAuthorization(AuthorizationPolicies.AdministratorOnly)
            .WithName("DeactivateUser")
            .WithSummary("Deactivates a user account and revokes its refresh tokens.")
            .WithDescription("Administrators only. An administrator cannot change their own account.")
            .Produces<UserProfileDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound);

        users.MapPut("/{id:guid}/roles", async (
                Guid id,
                ChangeRolesRequest request,
                ISender sender,
                CancellationToken cancellationToken) =>
            {
                var profile = await sender.SendAsync(
                    new ChangeUserRolesCommand(id, request.Roles),
                    cancellationToken);

                return Results.Ok(profile);
            })
            .RequireAuthorization(AuthorizationPolicies.AdministratorOnly)
            .WithName("ChangeUserRoles")
            .WithSummary("Replaces the roles of a user account.")
            .WithDescription(
                "Administrators only. An administrator cannot change their own roles, and the last " +
                "administrator cannot lose the administrator role. Refresh tokens of the user are revoked.")
            .Produces<UserProfileDto>(StatusCodes.Status200OK)
            .Produces<ApiResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiResponse>(StatusCodes.Status409Conflict);

        return group;
    }
}

/// <summary>Body of <c>PUT /api/v1/users/me</c>.</summary>
public sealed record UpdateProfileRequest(string DisplayName);

/// <summary>Body of <c>PUT /api/v1/users/{id}/roles</c>.</summary>
public sealed record ChangeRolesRequest(IReadOnlyList<string> Roles);
