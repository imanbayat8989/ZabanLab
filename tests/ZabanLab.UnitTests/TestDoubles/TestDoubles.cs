using System.Security.Cryptography;
using System.Text;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.UnitTests.TestDoubles;

internal sealed class FakeCurrentUser : ICurrentUser
{
    public Guid? UserId { get; init; } = Guid.CreateVersion7();

    public string? UserName { get; init; } = "researcher";

    public string? Email { get; init; } = "researcher@example.org";

    public string? IpAddress { get; init; } = "127.0.0.1";

    public bool IsAuthenticated => UserId is not null;

    public IReadOnlySet<string> Roles { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    public bool IsInRole(string role) => Roles.Contains(role);
}

internal sealed class FixedClock : IDateTimeProvider
{
    public FixedClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTimeOffset UtcNow { get; }

    public static FixedClock Default => new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
}

internal sealed class FakeJwtTokenService : IJwtTokenService
{
    public AccessToken CreateAccessToken(
        Guid userId,
        string userName,
        string? email,
        IEnumerable<string> roles) =>
        new($"access-token-for-{userId:N}", DateTimeOffset.UnixEpoch.AddHours(1));
}

internal sealed class FakeRefreshTokenService : IRefreshTokenService
{
    private int _counter;

    public RefreshTokenIssue Generate(Guid userId, DateTimeOffset issuedAtUtc, string? createdByIp)
    {
        var rawToken = $"raw-token-{Interlocked.Increment(ref _counter)}-{Guid.NewGuid():N}";

        var token = RefreshToken.Issue(userId, Hash(rawToken), issuedAtUtc, TimeSpan.FromDays(14), createdByIp);

        return new RefreshTokenIssue(rawToken, token);
    }

    public string Hash(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant();
}

internal sealed class InMemoryRefreshTokenStore : IRefreshTokenStore
{
    public List<RefreshToken> Tokens { get; } = [];

    public bool RevokeAllCalled { get; private set; }

    public bool FailNextRotation { get; set; }

    public Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        Tokens.Add(token);
        return Task.CompletedTask;
    }

    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(Tokens.FirstOrDefault(token => token.TokenHash == tokenHash));

    public Task<bool> TryRotateAsync(
        string tokenHash,
        DateTimeOffset revokedAtUtc,
        RefreshToken replacement,
        CancellationToken cancellationToken)
    {
        if (FailNextRotation)
        {
            return Task.FromResult(false);
        }

        var stored = Tokens.FirstOrDefault(token => token.TokenHash == tokenHash);

        if (stored is null ||
            stored.IsRevoked ||
            stored.UserId != replacement.UserId ||
            stored.IsExpired(revokedAtUtc))
        {
            return Task.FromResult(false);
        }

        stored.Revoke(revokedAtUtc, replacement.TokenHash);
        Tokens.Add(replacement);

        return Task.FromResult(true);
    }

    public Task RevokeAsync(
        string tokenHash,
        Guid userId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken)
    {
        Tokens.FirstOrDefault(token =>
            token.TokenHash == tokenHash && token.UserId == userId)?.Revoke(revokedAtUtc);
        return Task.CompletedTask;
    }

    public Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken)
    {
        RevokeAllCalled = true;

        var affected = 0;

        foreach (var token in Tokens.Where(token => token.UserId == userId && !token.IsRevoked))
        {
            token.Revoke(revokedAtUtc);
            affected++;
        }

        return Task.FromResult(affected);
    }
}

internal sealed class FakeUserAccountService : IUserAccountService
{
    public List<UserAccount> Accounts { get; } = [];

    public Queue<IdentityOperationResult> CreateResults { get; } = new();

    public Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Accounts.FirstOrDefault(account => account.Id == id));

    public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Accounts.FirstOrDefault(account =>
            string.Equals(account.Email, email, StringComparison.OrdinalIgnoreCase)));

    public Task<AuthenticationResult> AuthenticateAsync(
        string emailOrUserName,
        string password,
        CancellationToken cancellationToken)
    {
        var account = Accounts.FirstOrDefault(candidate =>
            string.Equals(candidate.Email, emailOrUserName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(candidate.UserName, emailOrUserName, StringComparison.OrdinalIgnoreCase));

        if (account is null)
        {
            return Task.FromResult(AuthenticationResult.Failure(AuthenticationStatus.InvalidCredentials));
        }

        if (!account.IsActive)
        {
            return Task.FromResult(AuthenticationResult.Failure(AuthenticationStatus.Inactive));
        }

        return Task.FromResult(password == "CorrectPassword!1"
            ? AuthenticationResult.Success(account)
            : AuthenticationResult.Failure(AuthenticationStatus.InvalidCredentials));
    }

    public Task<IdentityOperationResult> CreateAsync(
        string email,
        string displayName,
        string password,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken)
    {
        if (CreateResults.Count > 0)
        {
            return Task.FromResult(CreateResults.Dequeue());
        }

        if (Accounts.Any(account => string.Equals(account.Email, email, StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult(IdentityOperationResult.Failure(
                new IdentityErrorInfo("DuplicateEmail", "Email already taken.")));
        }

        Accounts.Add(new UserAccount(
            Guid.CreateVersion7(),
            email,
            email,
            displayName,
            true,
            roles.ToArray(),
            FixedClock.Default.UtcNow));

        return Task.FromResult(IdentityOperationResult.Success());
    }

    public Task<IdentityOperationResult> UpdateProfileAsync(
        Guid userId,
        string displayName,
        CancellationToken cancellationToken)
    {
        Replace(userId, account => account with { DisplayName = displayName });
        return Task.FromResult(IdentityOperationResult.Success());
    }

    public Task<IdentityOperationResult> SetActiveAsync(
        Guid userId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        if (Accounts.All(account => account.Id != userId))
        {
            return Task.FromResult(IdentityOperationResult.Failure(
                new IdentityErrorInfo("UserNotFound", "The account does not exist.")));
        }

        Replace(userId, account => account with { IsActive = isActive });
        return Task.FromResult(IdentityOperationResult.Success());
    }

    public Task<IdentityOperationResult> ReplaceRolesAsync(
        Guid userId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken)
    {
        Replace(userId, account => account with { Roles = roles.ToArray() });
        return Task.FromResult(IdentityOperationResult.Success());
    }

    public Task<(IReadOnlyList<UserAccount> Items, int TotalCount)> ListAsync(
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken)
    {
        var items = Accounts
            .Where(account => search is null ||
                              (account.Email ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return Task.FromResult(((IReadOnlyList<UserAccount>)items, items.Length));
    }

    public Task<int> CountUsersInRoleAsync(string role, CancellationToken cancellationToken) =>
        Task.FromResult(Accounts.Count(account =>
            account.IsActive && account.Roles.Contains(role, StringComparer.Ordinal)));

    private void Replace(Guid userId, Func<UserAccount, UserAccount> update)
    {
        var index = Accounts.FindIndex(account => account.Id == userId);

        if (index >= 0)
        {
            Accounts[index] = update(Accounts[index]);
        }
    }
}

internal sealed class InMemoryResearchProjectRepository : IResearchProjectRepository
{
    private readonly List<ResearchProject> _projects = [];

    public IReadOnlyList<ResearchProject> Projects => _projects;

    public Task<ResearchProject?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_projects.FirstOrDefault(project => project.Id == id && !project.IsDeleted));

    public Task<ResearchProject?> GetByIdIncludingDeletedAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_projects.FirstOrDefault(project => project.Id == id));

    public Task<bool> NameExistsForOwnerAsync(
        string name,
        Guid ownerId,
        Guid? excludeProjectId = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_projects.Any(project =>
            !project.IsDeleted &&
            project.OwnerId == ownerId &&
            project.Id != excludeProjectId &&
            string.Equals(project.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)));

    public Task<(IReadOnlyList<ResearchProject> Items, int TotalCount)> ListAsync(
        ProjectListFilter filter,
        CancellationToken cancellationToken = default)
    {
        var items = _projects
            .Where(project => !project.IsDeleted)
            .Where(project => filter.OwnerId is null || project.OwnerId == filter.OwnerId)
            .Where(project => filter.Status is null || project.Status == filter.Status)
            .Where(project => string.IsNullOrWhiteSpace(filter.Search) ||
                              project.Name.Contains(filter.Search, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return Task.FromResult(((IReadOnlyList<ResearchProject>)items, items.Length));
    }

    public Task<(IReadOnlyList<ResearchProject> Items, int TotalCount)> ListDeletedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var items = _projects
            .Where(project => project.IsDeleted)
            .OrderByDescending(project => project.DeletedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToArray();

        return Task.FromResult(((IReadOnlyList<ResearchProject>)items, items.Length));
    }

    public Task AddAsync(ResearchProject project, CancellationToken cancellationToken = default)
    {
        _projects.Add(project);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(ResearchProject project, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task DeleteAsync(ResearchProject project, CancellationToken cancellationToken = default)
    {
        _projects.Remove(project);
        return Task.CompletedTask;
    }
}
