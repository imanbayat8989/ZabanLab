using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Identity.Login;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class LoginCommandHandlerTests
{
    private static (LoginCommandHandler Handler, FakeUserAccountService Accounts, InMemoryRefreshTokenStore Store)
        CreateHandler(Guid? userId = null)
    {
        var accounts = new FakeUserAccountService();
        var store = new InMemoryRefreshTokenStore();
        var currentUser = new FakeCurrentUser { UserId = userId };

        accounts.Accounts.Add(new UserAccount(
            Guid.CreateVersion7(),
            "researcher@example.org",
            "researcher@example.org",
            "Researcher",
            true,
            [RoleNames.Researcher],
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));

        var handler = new LoginCommandHandler(
            accounts,
            new FakeRefreshTokenService(),
            store,
            new FakeJwtTokenService(),
            currentUser,
            FixedClock.Default);

        return (handler, accounts, store);
    }

    [Fact]
    public async Task Handle_ReturnsTokenPairForValidCredentials()
    {
        var (handler, _, store) = CreateHandler();

        var result = await handler.Handle(
            new LoginCommand("researcher@example.org", "CorrectPassword!1"),
            CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(result.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(result.RefreshToken));
        Assert.Equal("Bearer", result.TokenType);
        Assert.Equal(["Researcher"], result.User.Roles);
        Assert.Single(store.Tokens);
    }

    [Fact]
    public async Task Handle_StoresOnlyTheHashOfTheRefreshToken()
    {
        var (handler, _, store) = CreateHandler();

        var result = await handler.Handle(
            new LoginCommand("researcher@example.org", "CorrectPassword!1"),
            CancellationToken.None);

        var stored = Assert.Single(store.Tokens);
        Assert.NotEqual(result.RefreshToken, stored.TokenHash);
        Assert.Equal(64, stored.TokenHash.Length);
        Assert.DoesNotContain(result.RefreshToken, stored.TokenHash);
    }

    [Fact]
    public async Task Handle_RejectsWrongPasswordWithGenericMessage()
    {
        var (handler, _, store) = CreateHandler();

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => handler.Handle(
            new LoginCommand("researcher@example.org", "WrongPassword!1"),
            CancellationToken.None));

        Assert.Equal("The email or password is incorrect.", exception.Message);
        Assert.Empty(store.Tokens);
    }

    [Fact]
    public async Task Handle_UnknownEmailGetsTheSameMessage()
    {
        var (handler, _, _) = CreateHandler();

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => handler.Handle(
            new LoginCommand("nobody@example.org", "CorrectPassword!1"),
            CancellationToken.None));

        Assert.Equal("The email or password is incorrect.", exception.Message);
    }

    [Fact]
    public async Task Handle_RejectsInactiveAccount()
    {
        var (handler, accounts, _) = CreateHandler();

        accounts.Accounts[0] = accounts.Accounts[0] with { IsActive = false };

        await Assert.ThrowsAsync<UnauthorizedException>(() => handler.Handle(
            new LoginCommand("researcher@example.org", "CorrectPassword!1"),
            CancellationToken.None));
    }
}
