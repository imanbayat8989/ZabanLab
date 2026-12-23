using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Identity;
using ZabanLab.Application.Modules.Identity.ChangeUserRoles;
using ZabanLab.Application.Modules.Identity.ChangeUserStatus;
using ZabanLab.Application.Modules.Identity.GetUserById;
using ZabanLab.Application.Modules.Identity.ListUsers;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class UserManagementHandlerTests
{
    private readonly FakeUserAccountService _accounts = new();
    private readonly InMemoryRefreshTokenStore _store = new();
    private readonly Guid _administratorId = Guid.CreateVersion7();
    private readonly Guid _researcherId = Guid.CreateVersion7();

    public UserManagementHandlerTests()
    {
        _accounts.Accounts.Add(new UserAccount(
            _administratorId, "admin@example.org", "admin@example.org", "Admin", true,
            [RoleNames.Administrator], FixedClock.Default.UtcNow));

        _accounts.Accounts.Add(new UserAccount(
            _researcherId, "researcher@example.org", "researcher@example.org", "Researcher", true,
            [RoleNames.Researcher], FixedClock.Default.UtcNow));
    }

    private FakeCurrentUser Administrator => new()
    {
        UserId = _administratorId,
        Roles = new HashSet<string>([RoleNames.Administrator], StringComparer.Ordinal)
    };

    private FakeCurrentUser Researcher => new()
    {
        UserId = _researcherId,
        Roles = new HashSet<string>([RoleNames.Researcher], StringComparer.Ordinal)
    };

    [Fact]
    public async Task ListUsers_IsForbiddenForResearcher()
    {
        var handler = new ListUsersQueryHandler(_accounts, Researcher);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.Handle(new ListUsersQuery(), CancellationToken.None));
    }

    [Fact]
    public async Task ListUsers_ReturnsPageForAdministrator()
    {
        var handler = new ListUsersQueryHandler(_accounts, Administrator);

        var page = await handler.Handle(new ListUsersQuery(1, 10), CancellationToken.None);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.Items.Count);
        Assert.DoesNotContain(page.Items, item => item.Email == "secret-password-hash");
    }

    [Fact]
    public async Task GetUserById_IsForbiddenForAnotherResearcher()
    {
        var handler = new GetUserByIdQueryHandler(_accounts, Researcher);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.Handle(new GetUserByIdQuery(_administratorId), CancellationToken.None));
    }

    [Fact]
    public async Task GetUserById_AllowsOwnProfile()
    {
        var handler = new GetUserByIdQueryHandler(_accounts, Researcher);

        var profile = await handler.Handle(new GetUserByIdQuery(_researcherId), CancellationToken.None);

        Assert.Equal("researcher@example.org", profile.Email);
    }

    [Fact]
    public async Task ChangeRoles_AdministratorCannotChangeOwnRoles()
    {
        var handler = new ChangeUserRolesCommandHandler(_accounts, _store, Administrator, FixedClock.Default);

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new ChangeUserRolesCommand(_administratorId, [RoleNames.Administrator, RoleNames.Reviewer]),
            CancellationToken.None));
    }

    [Fact]
    public async Task ChangeRoles_ResearcherCannotPromoteThemselves()
    {
        var handler = new ChangeUserRolesCommandHandler(_accounts, _store, Researcher, FixedClock.Default);

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new ChangeUserRolesCommand(_researcherId, [RoleNames.Administrator]),
            CancellationToken.None));
    }

    [Fact]
    public async Task ChangeRoles_AdministratorCanPromoteAnotherUser()
    {
        var handler = new ChangeUserRolesCommandHandler(_accounts, _store, Administrator, FixedClock.Default);

        var profile = await handler.Handle(
            new ChangeUserRolesCommand(_researcherId, [RoleNames.Researcher, RoleNames.Reviewer]),
            CancellationToken.None);

        Assert.Equal([RoleNames.Researcher, RoleNames.Reviewer], profile.Roles);
        Assert.True(_store.RevokeAllCalled);
    }

    [Fact]
    public async Task ChangeRoles_ProtectsTheLastAdministrator()
    {
        var secondAdminId = Guid.CreateVersion7();

        _accounts.Accounts.Add(new UserAccount(
            secondAdminId, "admin2@example.org", "admin2@example.org", "Admin 2", true,
            [RoleNames.Administrator], FixedClock.Default.UtcNow));

        var caller = new FakeCurrentUser
        {
            UserId = secondAdminId,
            Roles = new HashSet<string>([RoleNames.Administrator], StringComparer.Ordinal)
        };

        // Remove the administrator role from the first admin while a second admin exists.
        var handler = new ChangeUserRolesCommandHandler(_accounts, _store, caller, FixedClock.Default);

        var profile = await handler.Handle(
            new ChangeUserRolesCommand(_administratorId, [RoleNames.Researcher]),
            CancellationToken.None);

        Assert.Equal([RoleNames.Researcher], profile.Roles);
    }

    [Fact]
    public async Task Deactivate_AdministratorCannotDeactivateSelf()
    {
        var handler = new ChangeUserStatusCommandHandler(_accounts, _store, Administrator, FixedClock.Default);

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(
            new ChangeUserStatusCommand(_administratorId, IsActive: false),
            CancellationToken.None));
    }

    [Fact]
    public async Task Deactivate_RevokesRefreshTokensOfTheUser()
    {
        var handler = new ChangeUserStatusCommandHandler(_accounts, _store, Administrator, FixedClock.Default);

        var profile = await handler.Handle(
            new ChangeUserStatusCommand(_researcherId, IsActive: false),
            CancellationToken.None);

        Assert.False(profile.IsActive);
        Assert.True(_store.RevokeAllCalled);
    }

    [Fact]
    public async Task Reactivate_SetsTheAccountActiveAgain()
    {
        _accounts.Accounts[1] = _accounts.Accounts[1] with { IsActive = false };

        var handler = new ChangeUserStatusCommandHandler(_accounts, _store, Administrator, FixedClock.Default);

        var profile = await handler.Handle(
            new ChangeUserStatusCommand(_researcherId, IsActive: true),
            CancellationToken.None);

        Assert.True(profile.IsActive);
    }
}
