namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// A user account as the application layer sees it. It never exposes Identity internals
/// such as the password hash, the security stamp or the concurrency stamp.
/// </summary>
public sealed record UserAccount(
    Guid Id,
    string? UserName,
    string? Email,
    string? DisplayName,
    bool IsActive,
    IReadOnlyList<string> Roles,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Outcome of a write operation against the identity store.
/// </summary>
public sealed record IdentityOperationResult(
    bool Succeeded,
    IReadOnlyList<IdentityErrorInfo> Errors)
{
    public static IdentityOperationResult Success() => new(true, []);

    public static IdentityOperationResult Failure(params IdentityErrorInfo[] errors) => new(false, errors);

    public bool HasError(string code) =>
        Errors.Any(error => string.Equals(error.Code, code, StringComparison.Ordinal));
}

/// <summary>
/// One Identity error, for example a duplicate email address.
/// </summary>
public sealed record IdentityErrorInfo(string Code, string Description);

public enum AuthenticationStatus
{
    Success = 0,
    InvalidCredentials = 1,
    LockedOut = 2,
    Inactive = 3
}

/// <summary>
/// Result of a credential check. The API maps every failure to the same generic 401 response,
/// so a caller cannot learn whether an email address exists.
/// </summary>
public sealed record AuthenticationResult(AuthenticationStatus Status, UserAccount? User)
{
    public static AuthenticationResult Success(UserAccount user) =>
        new(AuthenticationStatus.Success, user);

    public static AuthenticationResult Failure(AuthenticationStatus status) => new(status, null);
}

/// <summary>
/// Identity use cases. Implemented with ASP.NET Core Identity in Infrastructure.
/// </summary>
public interface IUserAccountService
{
    Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the password, counts failed attempts and applies lockout rules.
    /// </summary>
    Task<AuthenticationResult> AuthenticateAsync(
        string emailOrUserName,
        string password,
        CancellationToken cancellationToken);

    Task<IdentityOperationResult> CreateAsync(
        string email,
        string displayName,
        string password,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken);

    Task<IdentityOperationResult> UpdateProfileAsync(
        Guid userId,
        string displayName,
        CancellationToken cancellationToken);

    Task<IdentityOperationResult> SetActiveAsync(
        Guid userId,
        bool isActive,
        CancellationToken cancellationToken);

    Task<IdentityOperationResult> ReplaceRolesAsync(
        Guid userId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken);

    Task<(IReadOnlyList<UserAccount> Items, int TotalCount)> ListAsync(
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken);

    /// <summary>
    /// Number of active users in a role. Used to protect the last administrator account.
    /// </summary>
    Task<int> CountUsersInRoleAsync(string role, CancellationToken cancellationToken);
}
