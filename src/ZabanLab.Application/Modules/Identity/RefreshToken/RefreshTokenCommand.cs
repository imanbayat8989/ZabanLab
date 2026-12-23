using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.RefreshToken;

/// <summary>
/// Rotates a refresh token: the old token is revoked and a new pair of tokens is issued.
/// </summary>
public sealed record RefreshTokenCommand(string RefreshToken) : ICommand<AuthResultDto>;
