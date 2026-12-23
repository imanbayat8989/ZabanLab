using FluentValidation;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.Reviews.SubmitReviewDecision;

public sealed class SubmitReviewDecisionCommandValidator : AbstractValidator<SubmitReviewDecisionCommand>
{
    public SubmitReviewDecisionCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(command => command.ReviewId)
            .NotEmpty().WithMessage("A review identifier is required.");

        RuleFor(command => command.Decision)
            .NotEmpty().WithMessage("A decision is required.");

        RuleFor(command => command.Comment)
            .MaximumLength(ProjectReview.CommentMaxLength)
            .WithMessage($"A review comment cannot be longer than {ProjectReview.CommentMaxLength} characters.");
    }
}
