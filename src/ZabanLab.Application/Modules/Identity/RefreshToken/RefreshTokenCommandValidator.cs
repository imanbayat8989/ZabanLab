using FluentValidation;

namespace ZabanLab.Application.Modules.Identity.RefreshToken;

public sealed class RefreshTokenCommandValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenCommandValidator()
    {
        RuleFor(command => command.RefreshToken)
            .NotEmpty().WithMessage("A refresh token is required.")
            .MaximumLength(512);
    }
}
