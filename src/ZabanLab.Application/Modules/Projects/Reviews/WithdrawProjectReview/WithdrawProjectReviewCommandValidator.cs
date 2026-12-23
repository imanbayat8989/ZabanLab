using FluentValidation;

namespace ZabanLab.Application.Modules.Projects.Reviews.WithdrawProjectReview;

public sealed class WithdrawProjectReviewCommandValidator : AbstractValidator<WithdrawProjectReviewCommand>
{
    public WithdrawProjectReviewCommandValidator()
    {
        RuleFor(command => command.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");
    }
}
