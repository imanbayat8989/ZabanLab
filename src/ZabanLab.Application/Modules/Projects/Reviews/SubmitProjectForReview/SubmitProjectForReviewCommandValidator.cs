using FluentValidation;

namespace ZabanLab.Application.Modules.Projects.Reviews.SubmitProjectForReview;

public sealed class SubmitProjectForReviewCommandValidator : AbstractValidator<SubmitProjectForReviewCommand>
{
    public SubmitProjectForReviewCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");
    }
}
