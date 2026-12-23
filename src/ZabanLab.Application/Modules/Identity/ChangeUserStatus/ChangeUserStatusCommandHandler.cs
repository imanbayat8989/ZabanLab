using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.ChangeUserStatus;

public sealed class ChangeUserStatusCommandHandler
    : IRequestHandler<ChangeUserStatusCommand, UserProfileDto>
{
    private readonly IUserAccountService _accounts;
    private readonly IRefreshTokenStore _refreshTokens;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public ChangeUserStatusCommandHandler(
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
        ChangeUserStatusCommand request,
        CancellationToken cancellationToken)
    {
        var callerId = IdentityAuthorization.RequireAdministrator(_currentUser);

        if (request.UserId == callerId)
        {
            throw new ForbiddenException("You cannot change the status of your own account.");
        }

        var result = await _accounts.SetActiveAsync(request.UserId, request.IsActive, cancellationToken);

        if (!result.Succeeded)
        {
            throw new NotFoundException("User account", request.UserId);
        }

        // A deactivated user must lose every open session at once.
        if (!request.IsActive)
        {
            await _refreshTokens.RevokeAllForUserAsync(request.UserId, _clock.UtcNow, cancellationToken);
        }

        var account = await _accounts.FindByIdAsync(request.UserId, cancellationToken)
            ?? throw new NotFoundException("User account", request.UserId);

        return account.ToProfileDto();
    }
}
