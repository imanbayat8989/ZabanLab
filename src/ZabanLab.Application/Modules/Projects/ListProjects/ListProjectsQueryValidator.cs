using FluentValidation;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Application.Modules.Projects.ListProjects;

public sealed class ListProjectsQueryValidator : AbstractValidator<ListProjectsQuery>
{
    public static readonly string[] SortableFields = ["name", "status", "createdAtUtc", "updatedAtUtc"];

    public ListProjectsQueryValidator()
    {
        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");

        RuleFor(query => query.Search)
            .MaximumLength(200);

        RuleFor(query => query.Status)
            .Must(status => string.IsNullOrWhiteSpace(status) ||
                            (Enum.TryParse<ProjectStatus>(status, true, out var parsed) && Enum.IsDefined(parsed)))
            .WithMessage($"The status must be one of: {string.Join(", ", Enum.GetNames<ProjectStatus>())}.");

        RuleFor(query => query.SortBy)
            .Must(field => SortableFields.Contains(field, StringComparer.OrdinalIgnoreCase))
            .WithMessage($"Sort by one of: {string.Join(", ", SortableFields)}.");

        RuleFor(query => query.SortDirection)
            .Must(direction => string.Equals(direction, "asc", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase))
            .WithMessage("The sort direction must be 'asc' or 'desc'.");
    }
}
