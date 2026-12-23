using FluentValidation;

namespace ZabanLab.Application.Modules.Identity.RegisterUser;

public sealed class RegisterUserCommandValidator : AbstractValidator<RegisterUserCommand>
{
    public RegisterUserCommandValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty().WithMessage("An email address is required.")
            .MaximumLength(256)
            .EmailAddress().WithMessage("The email address is not valid.");

        RuleFor(command => command.DisplayName)
            .NotEmpty().WithMessage("A display name is required.")
            .MaximumLength(150)
            .WithMessage("A display name cannot be longer than 150 characters.");

        // Mirrors the Identity password policy, so the caller gets a clear message.
        RuleFor(command => command.Password)
            .NotEmpty().WithMessage("A password is required.")
            .MinimumLength(12).WithMessage("A password must have at least 12 characters.")
            .MaximumLength(128)
            .Matches("[A-Z]").WithMessage("A password must contain an upper case letter.")
            .Matches("[a-z]").WithMessage("A password must contain a lower case letter.")
            .Matches("[0-9]").WithMessage("A password must contain a digit.")
            .Matches("[^a-zA-Z0-9]").WithMessage("A password must contain a symbol.");
    }
}
