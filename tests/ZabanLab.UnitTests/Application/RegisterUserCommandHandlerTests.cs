using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Identity.RegisterUser;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class RegisterUserCommandHandlerTests
{
    [Fact]
    public async Task Handle_AssignsResearcherRoleOnly()
    {
        var accounts = new FakeUserAccountService();
        var handler = new RegisterUserCommandHandler(accounts);

        var profile = await handler.Handle(
            new RegisterUserCommand("New.User@Example.org", "CorrectHorse1!", "New User"),
            CancellationToken.None);

        Assert.Equal(["Researcher"], profile.Roles);
        Assert.True(profile.IsActive);
        Assert.Equal("New.User@Example.org", profile.Email);
        Assert.Single(accounts.Accounts);
    }

    [Fact]
    public async Task Handle_RejectsDuplicateEmail()
    {
        var accounts = new FakeUserAccountService();
        var handler = new RegisterUserCommandHandler(accounts);

        await handler.Handle(
            new RegisterUserCommand("same@example.org", "CorrectHorse1!", "First"),
            CancellationToken.None);

        await Assert.ThrowsAsync<ConflictException>(() => handler.Handle(
            new RegisterUserCommand("same@example.org", "CorrectHorse1!", "Second"),
            CancellationToken.None));
    }

    [Fact]
    public async Task Handle_TurnsPasswordErrorsIntoValidationDetails()
    {
        var accounts = new FakeUserAccountService();
        accounts.CreateResults.Enqueue(IdentityOperationResult.Failure(
            new IdentityErrorInfo("PasswordTooShort", "Passwords must be at least 12 characters.")));

        var handler = new RegisterUserCommandHandler(accounts);

        var exception = await Assert.ThrowsAsync<RequestValidationException>(() => handler.Handle(
            new RegisterUserCommand("user@example.org", "short", "User"),
            CancellationToken.None));

        Assert.True(exception.Errors.ContainsKey("Password"));
    }

    [Fact]
    public async Task Handle_NeverAssignsAdministratorThroughPublicRegistration()
    {
        var accounts = new FakeUserAccountService();
        var handler = new RegisterUserCommandHandler(accounts);

        await handler.Handle(
            new RegisterUserCommand("admin@example.org", "CorrectHorse1!", "Admin"),
            CancellationToken.None);

        var created = Assert.Single(accounts.Accounts);
        Assert.DoesNotContain(RoleNames.Administrator, created.Roles);
        Assert.DoesNotContain(RoleNames.Reviewer, created.Roles);
    }
}
