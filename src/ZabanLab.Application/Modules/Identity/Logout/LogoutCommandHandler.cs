using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.Logout;

public sealed class LogoutCommandHandler : IRequestHandler<LogoutCommand, Unit>
{
    private readonly IRefreshTokenStore _store;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public LogoutCommandHandler(
        IRefreshTokenStore store,
        IRefreshTokenService refreshTokens,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _store = store;
        _refreshTokens = refreshTokens;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Unit> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        var userId = IdentityAuthorization.RequireAuthenticatedUser(_currentUser);

        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            // Nothing to revoke. The response is the same, so a caller learns nothing.
            return Unit.Value;
        }

        var hash = _refreshTokens.Hash(request.RefreshToken);

        // Only the token owner can revoke it. Another user's token stays valid.
        await _store.RevokeAsync(hash, userId, _clock.UtcNow, cancellationToken);

        return Unit.Value;
    }
}
