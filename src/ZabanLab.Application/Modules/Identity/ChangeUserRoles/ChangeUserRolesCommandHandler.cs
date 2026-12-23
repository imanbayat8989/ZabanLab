using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Application.Modules.Identity.ChangeUserRoles;

public sealed class ChangeUserRolesCommandHandler
    : IRequestHandler<ChangeUserRolesCommand, UserProfileDto>
{
    private readonly IUserAccountService _accounts;
    private readonly IRefreshTokenStore _refreshTokens;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public ChangeUserRolesCommandHandler(
        IUserAccountService accounts,
        IRefreshTokenStore refreshTokens,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _accounts = accounts;
        _refreshTokens = refreshTokens;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<UserProfileDto> Handle(
        ChangeUserRolesCommand request,
        CancellationToken cancellationToken)
    {
        var callerId = IdentityAuthorization.RequireAdministrator(_currentUser);

        // An administrator must not change their own roles: this blocks self-promotion and
        // prevents an administrator from locking themselves out.
        if (request.UserId == callerId)
        {
            throw new ForbiddenException("You cannot change your own roles.");
        }

        var account = await _accounts.FindByIdAsync(request.UserId, cancellationToken)
            ?? throw new NotFoundException("User account", request.UserId);

        var removesAdministrator = account.Roles.Contains(RoleNames.Administrator, StringComparer.Ordinal) &&
                                   !request.Roles.Contains(RoleNames.Administrator, StringComparer.Ordinal);

        if (removesAdministrator &&
            await _accounts.CountUsersInRoleAsync(RoleNames.Administrator, cancellationToken) <= 1)
        {
            throw new ConflictException("The last administrator cannot lose the administrator role.");
        }

        var result = await _accounts.ReplaceRolesAsync(request.UserId, request.Roles, cancellationToken);

        if (!result.Succeeded)
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["Roles"] = result.Errors.Select(error => error.Description).ToArray()
            });
        }

        // Access tokens carry roles until they expire. Revoke refresh tokens so the client
        // must sign in again and receives the new roles.
        await _refreshTokens.RevokeAllForUserAsync(request.UserId, _clock.UtcNow, cancellationToken);

        var updated = await _accounts.FindByIdAsync(request.UserId, cancellationToken)
            ?? throw new NotFoundException("User account", request.UserId);

        return updated.ToProfileDto();
    }
}
