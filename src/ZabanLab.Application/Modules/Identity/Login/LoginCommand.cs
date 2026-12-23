using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.Login;

/// <summary>
/// Exchanges an email address and password for an access token and a refresh token.
/// </summary>
public sealed record LoginCommand(string Email, string Password) : ICommand<AuthResultDto>;
