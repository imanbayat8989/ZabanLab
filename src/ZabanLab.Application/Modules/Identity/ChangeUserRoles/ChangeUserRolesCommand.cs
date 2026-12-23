using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.ChangeUserRoles;

/// <summary>
/// Replaces the roles of an account. Administrators only, and never their own roles.
/// </summary>
public sealed record ChangeUserRolesCommand(Guid UserId, IReadOnlyList<string> Roles)
    : ICommand<UserProfileDto>;
