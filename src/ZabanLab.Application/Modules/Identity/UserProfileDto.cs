using ZabanLab.Application.Common.Abstractions;

namespace ZabanLab.Application.Modules.Identity;

/// <summary>
/// Public shape of a user. It never contains Identity internals such as the password hash,
/// the security stamp or the concurrency stamp.
/// </summary>
public sealed record UserProfileDto(
    Guid Id,
    string? Email,
    string? UserName,
    string? DisplayName,
    IReadOnlyList<string> Roles,
    bool IsActive,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Result of a successful register or login call.
/// </summary>
public sealed record AuthResultDto(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAtUtc,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAtUtc,
    UserProfileDto User);

internal static class UserProfileMappings
{
    public static UserProfileDto ToProfileDto(this UserAccount account) =>
        new(
            account.Id,
            account.Email,
            account.UserName,
            account.DisplayName,
            account.Roles,
            account.IsActive,
            account.CreatedAtUtc);
}
