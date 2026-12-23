using FluentValidation;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.UpdateProject;

public sealed class UpdateProjectCommandValidator : AbstractValidator<UpdateProjectCommand>
{
    public UpdateProjectCommandValidator()
    {
        RuleFor(command => command.Id)
            .NotEmpty().WithMessage("A project identifier is required.");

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

        RuleFor(command => command.Status)
            .Must(status => string.IsNullOrWhiteSpace(status) ||
                            (Enum.TryParse<ProjectStatus>(status, true, out var parsed) &&
                             parsed is ProjectStatus.Draft or ProjectStatus.Active or ProjectStatus.Archived))
            .WithMessage("The status must be one of: Draft, Active, Archived.");
    }
}
