using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Infrastructure.Identity;

/// <summary>
/// Identity-backed implementation of the user use cases. Every method returns application
/// models, so Identity types never leave this project.
/// </summary>
public sealed class UserAccountService : IUserAccountService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly RoleManager<ApplicationRole> _roles;
    private readonly IDateTimeProvider _clock;

    /// <summary>
    /// Hash of a random password. It is verified for unknown accounts, so a login attempt
    /// takes about the same time whether or not the email address exists. It is created on
    /// first use, so other requests do not pay for a hash computation.
    /// </summary>
    private readonly Lazy<string> _decoyPasswordHash;

    public UserAccountService(
        UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn,
        RoleManager<ApplicationRole> roles,
        IDateTimeProvider clock)
    {
        _users = users;
        _signIn = signIn;
        _roles = roles;
        _clock = clock;

        _decoyPasswordHash = new Lazy<string>(() =>
            _users.PasswordHasher.HashPassword(new ApplicationUser(), Guid.NewGuid().ToString()));
    }

    public async Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await _users.FindByIdAsync(id.ToString());

        return user is null ? null : await ToAccountAsync(user, cancellationToken);
    }

    public async Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var user = await _users.FindByEmailAsync(email);

        return user is null ? null : await ToAccountAsync(user, cancellationToken);
    }

    public async Task<AuthenticationResult> AuthenticateAsync(
        string emailOrUserName,
        string password,
        CancellationToken cancellationToken)
    {
        var user = await _users.FindByEmailAsync(emailOrUserName)
                   ?? await _users.FindByNameAsync(emailOrUserName);

        if (user is null)
        {
            // Consume time comparable to a real password check.
            _users.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), _decoyPasswordHash.Value, password);
            return AuthenticationResult.Failure(AuthenticationStatus.InvalidCredentials);
        }

        if (!user.IsActive)
        {
            return AuthenticationResult.Failure(AuthenticationStatus.Inactive);
        }

        var result = await _signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            return AuthenticationResult.Success(await ToAccountAsync(user, cancellationToken));
        }

        return result.IsLockedOut
            ? AuthenticationResult.Failure(AuthenticationStatus.LockedOut)
            : AuthenticationResult.Failure(AuthenticationStatus.InvalidCredentials);
    }

    public async Task<IdentityOperationResult> CreateAsync(
        string email,
        string displayName,
        string password,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DisplayName = displayName.Trim(),
            IsActive = true,
            CreatedAtUtc = _clock.UtcNow
        };

        var created = await _users.CreateAsync(user, password);

        if (!created.Succeeded)
        {
            return Map(created);
        }

        if (roles.Count == 0)
        {
            return IdentityOperationResult.Success();
        }

        var rolesResult = await _users.AddToRolesAsync(user, roles);

        return rolesResult.Succeeded ? IdentityOperationResult.Success() : Map(rolesResult);
    }

    public async Task<IdentityOperationResult> UpdateProfileAsync(
        Guid userId,
        string displayName,
        CancellationToken cancellationToken)
    {
        var user = await _users.FindByIdAsync(userId.ToString());

        if (user is null)
        {
            return IdentityOperationResult.Failure(new IdentityErrorInfo("UserNotFound", "The account does not exist."));
        }

        user.DisplayName = displayName.Trim();

        var updated = await _users.UpdateAsync(user);

        return updated.Succeeded ? IdentityOperationResult.Success() : Map(updated);
    }

    public async Task<IdentityOperationResult> SetActiveAsync(
        Guid userId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        var user = await _users.FindByIdAsync(userId.ToString());

        if (user is null)
        {
            return IdentityOperationResult.Failure(new IdentityErrorInfo("UserNotFound", "The account does not exist."));
        }

        if (user.IsActive == isActive)
        {
            return IdentityOperationResult.Success();
        }

        user.IsActive = isActive;

        var updated = await _users.UpdateAsync(user);

        return updated.Succeeded ? IdentityOperationResult.Success() : Map(updated);
    }

    public async Task<IdentityOperationResult> ReplaceRolesAsync(
        Guid userId,
        IReadOnlyCollection<string> roles,
        CancellationToken cancellationToken)
    {
        var user = await _users.FindByIdAsync(userId.ToString());

        if (user is null)
        {
            return IdentityOperationResult.Failure(new IdentityErrorInfo("UserNotFound", "The account does not exist."));
        }

        var currentRoles = await _users.GetRolesAsync(user);

        var toRemove = currentRoles
            .Where(role => !roles.Contains(role, StringComparer.Ordinal))
            .ToArray();

        var toAdd = roles
            .Where(role => !currentRoles.Contains(role, StringComparer.Ordinal))
            .ToArray();

        if (toRemove.Length > 0)
        {
            var removed = await _users.RemoveFromRolesAsync(user, toRemove);

            if (!removed.Succeeded)
            {
                return Map(removed);
            }
        }

        if (toAdd.Length > 0)
        {
            var added = await _users.AddToRolesAsync(user, toAdd);

            if (!added.Succeeded)
            {
                return Map(added);
            }
        }

        return IdentityOperationResult.Success();
    }

    public async Task<(IReadOnlyList<UserAccount> Items, int TotalCount)> ListAsync(
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken)
    {
        var query = _users.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalized = search.Trim().ToUpperInvariant();

            query = query.Where(user =>
                (user.NormalizedEmail != null && user.NormalizedEmail.Contains(normalized)) ||
                (user.NormalizedUserName != null && user.NormalizedUserName.Contains(normalized)) ||
                (user.DisplayName != null && EF.Functions.ILike(user.DisplayName, $"%{search.Trim()}%")));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var users = await query
            .OrderByDescending(user => user.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = new List<UserAccount>(users.Count);

        foreach (var user in users)
        {
            items.Add(await ToAccountAsync(user, cancellationToken));
        }

        return (items, totalCount);
    }

    public async Task<int> CountUsersInRoleAsync(string role, CancellationToken cancellationToken)
    {
        if (!await _roles.RoleExistsAsync(role))
        {
            return 0;
        }

        var users = await _users.GetUsersInRoleAsync(role);

        return users.Count(user => user.IsActive);
    }

    private async Task<UserAccount> ToAccountAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var roles = await _users.GetRolesAsync(user);

        return new UserAccount(
            user.Id,
            user.UserName,
            user.Email,
            user.DisplayName,
            user.IsActive,
            roles.OrderBy(role => role, StringComparer.Ordinal).ToArray(),
            user.CreatedAtUtc);
    }

    private static IdentityOperationResult Map(IdentityResult result) =>
        IdentityOperationResult.Failure(
            result.Errors.Select(error => new IdentityErrorInfo(error.Code, error.Description)).ToArray());
}
