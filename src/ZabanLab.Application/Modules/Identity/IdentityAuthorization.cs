using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Application.Modules.Identity;

/// <summary>
/// Shared authorization checks for identity use cases. Endpoints also use role policies;
/// these checks are the business-level rule, so a handler is safe on its own.
/// </summary>
internal static class IdentityAuthorization
{
    public static Guid RequireAuthenticatedUser(ICurrentUser currentUser) =>
        currentUser.UserId ?? throw new UnauthorizedException();

    public static Guid RequireAdministrator(ICurrentUser currentUser)
    {
        var userId = RequireAuthenticatedUser(currentUser);

        if (!currentUser.IsInRole(RoleNames.Administrator))
        {
            throw new ForbiddenException("Only an administrator can do this.");
        }

        return userId;
    }
}
