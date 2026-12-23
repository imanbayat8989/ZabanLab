using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;

namespace ZabanLab.Application.Modules.Identity;

/// <summary>
/// Creates the access token and a fresh refresh token for a user. Login and refresh share it,
/// so both paths always follow the same rules.
/// </summary>
internal static class AuthTokenFactory
{
    public static (AccessToken AccessToken, RefreshTokenIssue Refresh) Create(
        UserAccount user,
        string? ipAddress,
        DateTimeOffset now,
        IJwtTokenService jwtTokens,
        IRefreshTokenService refreshTokens)
    {
        if (!user.IsActive)
        {
            throw new UnauthorizedException("The account is not active.");
        }

        var accessToken = jwtTokens.CreateAccessToken(
            user.Id,
            user.UserName ?? user.Email ?? user.Id.ToString(),
            user.Email,
            user.Roles);

        var issue = refreshTokens.Generate(user.Id, now, ipAddress);

        return (accessToken, issue);
    }

    public static async Task<AuthResultDto> IssueAsync(
        UserAccount user,
        string? ipAddress,
        DateTimeOffset now,
        IJwtTokenService jwtTokens,
        IRefreshTokenService refreshTokens,
        IRefreshTokenStore store,
        CancellationToken cancellationToken)
    {
        var (accessToken, issue) = Create(user, ipAddress, now, jwtTokens, refreshTokens);

        await store.AddAsync(issue.Token, cancellationToken);

        return ToResult(user, accessToken, issue);
    }

    public static AuthResultDto ToResult(
        UserAccount user,
        AccessToken accessToken,
        RefreshTokenIssue issue) =>
        new(
            accessToken.Token,
            accessToken.TokenType,
            accessToken.ExpiresAtUtc,
            issue.RawToken,
            issue.Token.ExpiresAtUtc,
            user.ToProfileDto());
}
