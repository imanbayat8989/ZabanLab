using FluentValidation;

namespace ZabanLab.Application.Modules.Identity.Login;

public sealed class LoginCommandValidator : AbstractValidator<LoginCommand>
{
    public LoginCommandValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty().WithMessage("An email address is required.")
            .EmailAddress().WithMessage("The email address is not valid.");

        RuleFor(command => command.Password)
            .NotEmpty().WithMessage("A password is required.");
    }
}
