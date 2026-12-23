using ZabanLab.Application.Modules.Identity.ChangeUserRoles;
using ZabanLab.Application.Modules.Identity.Login;
using ZabanLab.Application.Modules.Identity.RegisterUser;

namespace ZabanLab.UnitTests.Application;

public sealed class IdentityValidatorTests
{
    private const string StrongPassword = "CorrectHorse1!";

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("no-at-sign")]
    public void Register_RejectsInvalidEmail(string email)
    {
        var result = new RegisterUserCommandValidator().Validate(
            new RegisterUserCommand(email, StrongPassword, "Researcher"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(RegisterUserCommand.Email));
    }

    [Theory]
    [InlineData("short1!A")]
    [InlineData("alllowercase1!")]
    [InlineData("ALLUPPERCASE1!")]
    [InlineData("NoDigitsHere!!")]
    [InlineData("NoSymbols12345")]
    public void Register_RejectsWeakPassword(string password)
    {
        var result = new RegisterUserCommandValidator().Validate(
            new RegisterUserCommand("user@example.org", password, "Researcher"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(RegisterUserCommand.Password));
    }

    [Fact]
    public void Register_RejectsMissingDisplayName()
    {
        var result = new RegisterUserCommandValidator().Validate(
            new RegisterUserCommand("user@example.org", StrongPassword, " "));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(RegisterUserCommand.DisplayName));
    }

    [Fact]
    public void Register_AcceptsValidInput()
    {
        var result = new RegisterUserCommandValidator().Validate(
            new RegisterUserCommand("user@example.org", StrongPassword, "Persian NLP researcher"));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Login_RequiresEmailAndPassword()
    {
        var result = new LoginCommandValidator().Validate(new LoginCommand("", ""));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(LoginCommand.Email));
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(LoginCommand.Password));
    }

    [Fact]
    public void Login_RejectsMalformedEmail()
    {
        var result = new LoginCommandValidator().Validate(new LoginCommand("user", "secret"));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ChangeRoles_RejectsUnknownRole()
    {
        var result = new ChangeUserRolesCommandValidator().Validate(
            new ChangeUserRolesCommand(Guid.CreateVersion7(), ["SuperUser"]));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(ChangeUserRolesCommand.Roles));
    }

    [Fact]
    public void ChangeRoles_RejectsEmptyRoleList()
    {
        var result = new ChangeUserRolesCommandValidator().Validate(
            new ChangeUserRolesCommand(Guid.CreateVersion7(), []));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void ChangeRoles_AcceptsKnownRoles()
    {
        var result = new ChangeUserRolesCommandValidator().Validate(
            new ChangeUserRolesCommand(Guid.CreateVersion7(), ["Researcher", "Reviewer"]));

        Assert.True(result.IsValid);
    }
}
