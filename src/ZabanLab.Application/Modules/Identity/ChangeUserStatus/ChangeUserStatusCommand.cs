using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.ChangeUserStatus;

/// <summary>
/// Activates or deactivates an account. Administrators only, and never their own account.
/// </summary>
public sealed record ChangeUserStatusCommand(Guid UserId, bool IsActive) : ICommand<UserProfileDto>;
