using FluentValidation;

namespace ZabanLab.Application.Modules.Projects.Audit.ListDeletedProjects;

public sealed class ListDeletedProjectsQueryValidator : AbstractValidator<ListDeletedProjectsQuery>
{
    public ListDeletedProjectsQueryValidator()
    {
        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");
    }
}
