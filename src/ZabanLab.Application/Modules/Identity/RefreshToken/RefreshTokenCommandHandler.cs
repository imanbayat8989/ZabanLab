using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.RefreshToken;

public sealed class RefreshTokenCommandHandler : IRequestHandler<RefreshTokenCommand, AuthResultDto>
{
    private const string InvalidTokenMessage = "The refresh token is not valid.";

    private readonly IRefreshTokenStore _store;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly IUserAccountService _accounts;
    private readonly IJwtTokenService _jwtTokens;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public RefreshTokenCommandHandler(
        IRefreshTokenStore store,
        IRefreshTokenService refreshTokens,
        IUserAccountService accounts,
        IJwtTokenService jwtTokens,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _store = store;
        _refreshTokens = refreshTokens;
        _accounts = accounts;
        _jwtTokens = jwtTokens;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<AuthResultDto> Handle(RefreshTokenCommand request, CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        var hash = _refreshTokens.Hash(request.RefreshToken);
        var stored = await _store.GetByHashAsync(hash, cancellationToken);

        if (stored is null)
        {
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        // A revoked token that is presented again means theft or replay. End every session
        // of that user, so the attacker and the victim both have to sign in again.
        if (stored.IsRevoked)
        {
            await _store.RevokeAllForUserAsync(stored.UserId, now, cancellationToken);
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        if (stored.IsExpired(now))
        {
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        var user = await _accounts.FindByIdAsync(stored.UserId, cancellationToken);

        if (user is null || !user.IsActive)
        {
            await _store.RevokeAllForUserAsync(stored.UserId, now, cancellationToken);
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        var (accessToken, issue) = AuthTokenFactory.Create(
            user,
            _currentUser.IpAddress,
            now,
            _jwtTokens,
            _refreshTokens);

        // Atomic compare-and-set: only one request can rotate this token.
        if (!await _store.TryRotateAsync(hash, now, issue.Token, cancellationToken))
        {
            await _store.RevokeAllForUserAsync(user.Id, now, cancellationToken);
            throw new UnauthorizedException(InvalidTokenMessage);
        }

        return AuthTokenFactory.ToResult(user, accessToken, issue);
    }
}
