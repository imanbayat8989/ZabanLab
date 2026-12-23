using FluentValidation;

namespace ZabanLab.Application.Modules.Projects.Reviews.ListProjectReviews;

public sealed class ListProjectReviewsQueryValidator : AbstractValidator<ListProjectReviewsQuery>
{
    public ListProjectReviewsQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.Round)
            .GreaterThanOrEqualTo(1)
            .When(query => query.Round.HasValue)
            .WithMessage("The review round must be at least 1.");
    }
}
