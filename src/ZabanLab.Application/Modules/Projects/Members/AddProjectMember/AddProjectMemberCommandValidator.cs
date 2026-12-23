using FluentValidation;

namespace ZabanLab.Application.Modules.Projects.Members.AddProjectMember;

public sealed class AddProjectMemberCommandValidator : AbstractValidator<AddProjectMemberCommand>
{
    public AddProjectMemberCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.UserId)
            .NotEmpty().WithMessage("A user identifier is required.");

        RuleFor(command => command.Role)
            .NotEmpty().WithMessage("A project role is required.");
    }
}
