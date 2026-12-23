using FluentValidation;

namespace ZabanLab.Application.Modules.Identity.UpdateProfile;

public sealed class UpdateProfileCommandValidator : AbstractValidator<UpdateProfileCommand>
{
    public UpdateProfileCommandValidator()
    {
        RuleFor(command => command.DisplayName)
            .NotEmpty().WithMessage("A display name is required.")
            .MaximumLength(150)
            .WithMessage("A display name cannot be longer than 150 characters.");
    }
}
