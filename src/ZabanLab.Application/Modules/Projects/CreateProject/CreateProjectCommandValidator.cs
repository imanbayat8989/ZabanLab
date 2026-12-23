using FluentValidation;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.CreateProject;

public sealed class CreateProjectCommandValidator : AbstractValidator<CreateProjectCommand>
{
    public CreateProjectCommandValidator()
    {
        RuleFor(command => command.Name)
            .NotEmpty().WithMessage("A project name is required.")
            .MaximumLength(ResearchProject.NameMaxLength)
            .WithMessage($"A project name cannot be longer than {ResearchProject.NameMaxLength} characters.");

        RuleFor(command => command.Description)
            .MaximumLength(ResearchProject.DescriptionMaxLength)
            .WithMessage($"A project description cannot be longer than {ResearchProject.DescriptionMaxLength} characters.");

        RuleFor(command => command.Objectives)
            .MaximumLength(ResearchProject.ObjectivesMaxLength)
            .WithMessage($"Project objectives cannot be longer than {ResearchProject.ObjectivesMaxLength} characters.");

        RuleFor(command => command.Methodology)
            .MaximumLength(ResearchProject.MethodologyMaxLength)
            .WithMessage($"A project methodology cannot be longer than {ResearchProject.MethodologyMaxLength} characters.");
    }
}
