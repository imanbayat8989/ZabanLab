using FluentValidation;

namespace ZabanLab.Application.Modules.Projects.Activity.GetProjectActivity;

public sealed class GetProjectActivityQueryValidator : AbstractValidator<GetProjectActivityQuery>
{
    public GetProjectActivityQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");
    }
}
