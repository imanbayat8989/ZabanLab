using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;

namespace ZabanLab.Application.Modules.Identity.Login;

public sealed class LoginCommandHandler : IRequestHandler<LoginCommand, AuthResultDto>
{
    /// <summary>
    /// One message for every failure, so a caller cannot learn whether an email address exists.
    /// </summary>
    private const string InvalidCredentialsMessage = "The email or password is incorrect.";

    private readonly IUserAccountService _accounts;
    private readonly IRefreshTokenService _refreshTokens;
    private readonly IRefreshTokenStore _refreshTokenStore;
    private readonly IJwtTokenService _jwtTokens;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public LoginCommandHandler(
        IUserAccountService accounts,
        IRefreshTokenService refreshTokens,
        IRefreshTokenStore refreshTokenStore,
        IJwtTokenService jwtTokens,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _accounts = accounts;
        _refreshTokens = refreshTokens;
        _refreshTokenStore = refreshTokenStore;
        _jwtTokens = jwtTokens;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<AuthResultDto> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var authentication = await _accounts.AuthenticateAsync(
            request.Email.Trim(),
            request.Password,
            cancellationToken);

        if (authentication is not { Status: AuthenticationStatus.Success, User: { } user } || !user.IsActive)
        {
            throw new UnauthorizedException(InvalidCredentialsMessage);
        }

        return await AuthTokenFactory.IssueAsync(
            user,
            _currentUser.IpAddress,
            _clock.UtcNow,
            _jwtTokens,
            _refreshTokens,
            _refreshTokenStore,
            cancellationToken);
    }
}
