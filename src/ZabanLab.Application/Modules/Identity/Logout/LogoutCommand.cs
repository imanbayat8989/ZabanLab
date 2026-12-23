using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.Logout;

/// <summary>
/// Revokes the refresh token of the current session.
/// </summary>
public sealed record LogoutCommand(string? RefreshToken) : ICommand<Unit>;
