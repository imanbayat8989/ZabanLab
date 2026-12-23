using FluentValidation;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Application.Modules.Identity.ChangeUserRoles;

public sealed class ChangeUserRolesCommandValidator : AbstractValidator<ChangeUserRolesCommand>
{
    public ChangeUserRolesCommandValidator()
    {
        RuleFor(command => command.Roles)
            .NotEmpty().WithMessage("At least one role is required.")
            .Must(roles => roles.All(role => RoleNames.All.Contains(role, StringComparer.Ordinal)))
            .WithMessage($"A role must be one of: {string.Join(", ", RoleNames.All)}.");

        RuleFor(command => command.Roles)
            .Must(roles => roles.Distinct(StringComparer.Ordinal).Count() == roles.Count)
            .WithMessage("A role cannot be listed twice.");
    }
}
