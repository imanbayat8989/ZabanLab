using System.Security.Cryptography;
using System.Text;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Identity.RefreshToken;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class RefreshTokenCommandHandlerTests
{
    private const string HashedPassword = "CorrectPassword!1";

    private readonly FakeUserAccountService _accounts = new();
    private readonly InMemoryRefreshTokenStore _store = new();
    private readonly FakeRefreshTokenService _refreshTokens = new();
    private readonly RefreshTokenCommandHandler _handler;
    private readonly UserAccount _user;

    public RefreshTokenCommandHandlerTests()
    {
        _user = new UserAccount(
            Guid.CreateVersion7(),
            "researcher@example.org",
            "researcher@example.org",
            "Researcher",
            true,
            [RoleNames.Researcher],
            FixedClock.Default.UtcNow);

        _accounts.Accounts.Add(_user);

        _handler = new RefreshTokenCommandHandler(
            _store,
            _refreshTokens,
            _accounts,
            new FakeJwtTokenService(),
            new FakeCurrentUser { UserId = _user.Id },
            FixedClock.Default);
    }

    private string IssueToken(DateTimeOffset issuedAtUtc)
    {
        var issue = _refreshTokens.Generate(_user.Id, issuedAtUtc, "127.0.0.1");
        _store.Tokens.Add(issue.Token);
        return issue.RawToken;
    }

    [Fact]
    public async Task Handle_RotatesTokenAndRevokesTheOldOne()
    {
        var rawToken = IssueToken(FixedClock.Default.UtcNow);

        var result = await _handler.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None);

        Assert.NotEqual(rawToken, result.RefreshToken);
        Assert.Equal(2, _store.Tokens.Count);

        var oldToken = _store.Tokens[0];
        Assert.True(oldToken.IsRevoked);
        Assert.Equal(_refreshTokens.Hash(result.RefreshToken), oldToken.ReplacedByTokenHash);
        Assert.False(_store.RevokeAllCalled);
    }

    [Fact]
    public async Task Handle_RejectsExpiredToken()
    {
        var rawToken = IssueToken(FixedClock.Default.UtcNow.AddDays(-30));

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            _handler.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None));

        Assert.False(_store.RevokeAllCalled);
    }

    [Fact]
    public async Task Handle_DetectsReuseOfARotatedTokenAndEndsAllSessions()
    {
        var rawToken = IssueToken(FixedClock.Default.UtcNow);

        await _handler.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None);

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            _handler.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None));

        Assert.True(_store.RevokeAllCalled);
        Assert.All(_store.Tokens, token => Assert.True(token.IsRevoked));
    }

    [Fact]
    public async Task Handle_RejectsUnknownToken()
    {
        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            _handler.Handle(new RefreshTokenCommand("not-a-real-token"), CancellationToken.None));
    }

    [Fact]
    public async Task Handle_TreatsLostRaceAsReuse()
    {
        var rawToken = IssueToken(FixedClock.Default.UtcNow);
        _store.FailNextRotation = true;

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            _handler.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None));

        Assert.True(_store.RevokeAllCalled);
    }

    [Fact]
    public async Task Handle_RejectsTokenOfDeactivatedUser()
    {
        var rawToken = IssueToken(FixedClock.Default.UtcNow);
        _accounts.Accounts[0] = _accounts.Accounts[0] with { IsActive = false };

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            _handler.Handle(new RefreshTokenCommand(rawToken), CancellationToken.None));

        Assert.True(_store.RevokeAllCalled);
    }

    [Fact]
    public void Hash_IsStableAndNotTheRawValue()
    {
        var hash = _refreshTokens.Hash("abc");

        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, _refreshTokens.Hash("abc"));
        Assert.NotEqual(hash, _refreshTokens.Hash("abd"));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("abc"))).ToLowerInvariant(), hash);
    }
}
