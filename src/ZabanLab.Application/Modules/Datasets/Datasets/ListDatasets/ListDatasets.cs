using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Datasets.Datasets.ListDatasets;

public sealed record ListDatasetsQuery(
    Guid ProjectId,
    int Page = 1,
    int PageSize = 20,
    string? Status = null,
    string? Search = null,
    string SortBy = "createdAtUtc",
    string SortDirection = "desc",
    bool IncludeDeleted = false) : IQuery<PagedResult<DatasetDto>>;

public sealed class ListDatasetsQueryValidator : AbstractValidator<ListDatasetsQuery>
{
    public static readonly string[] SortableFields =
        ["name", "status", "createdAtUtc", "updatedAtUtc", "latestVersionNumber"];

    public ListDatasetsQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");

        RuleFor(query => query.Search)
            .MaximumLength(200);

        RuleFor(query => query.Status)
            .Must(status => string.IsNullOrWhiteSpace(status) ||
                            (Enum.TryParse<DatasetStatus>(status, true, out var parsed) &&
                             Enum.IsDefined(parsed)))
            .WithMessage($"The status must be one of: {string.Join(", ", Enum.GetNames<DatasetStatus>())}.");

        RuleFor(query => query.SortBy)
            .Must(field => SortableFields.Contains(field, StringComparer.OrdinalIgnoreCase))
            .WithMessage($"Sort by one of: {string.Join(", ", SortableFields)}.");

        RuleFor(query => query.SortDirection)
            .Must(direction => string.Equals(direction, "asc", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase))
            .WithMessage("The sort direction must be 'asc' or 'desc'.");
    }
}

public sealed class ListDatasetsQueryHandler : IRequestHandler<ListDatasetsQuery, PagedResult<DatasetDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public ListDatasetsQueryHandler(
        IDatasetRepository datasets,
        IDatasetVersionRepository versions,
        IResearchProjectRepository projects,
        IProjectMemberRepository members,
        ICurrentUser currentUser)
    {
        _datasets = datasets;
        _versions = versions;
        _projects = projects;
        _members = members;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<DatasetDto>> Handle(
        ListDatasetsQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (project, _) = await DatasetAuthorization.LoadProjectAsync(
            request.ProjectId,
            request.IncludeDeleted,
            DatasetOperation.ViewDataset,
            "You are not allowed to read the datasets of this project.",
            _projects,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var status = ParseStatus(request.Status);
        var filter = new DatasetListFilter(
            project.Id,
            request.Page,
            request.PageSize,
            status,
            string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            request.SortBy,
            string.Equals(request.SortDirection, "desc", StringComparison.OrdinalIgnoreCase),
            request.IncludeDeleted);

        var (items, totalCount) = await _datasets.ListAsync(filter, cancellationToken);
        var dtos = new List<DatasetDto>(items.Count);

        foreach (var dataset in items)
        {
            var numbers = await _versions.GetVersionNumbersAsync(dataset.Id, cancellationToken);
            dtos.Add(dataset.ToDto(numbers.DraftVersionNumber, numbers.LatestPublishedVersionNumber));
        }

        return new PagedResult<DatasetDto>(
            dtos,
            request.Page,
            request.PageSize,
            totalCount);
    }

    private static DatasetStatus? ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Enum.TryParse<DatasetStatus>(value, true, out var status) && Enum.IsDefined(status))
        {
            return status;
        }

        throw new RequestValidationException(new Dictionary<string, string[]>
        {
            ["Status"] = [$"The status must be one of: {string.Join(", ", Enum.GetNames<DatasetStatus>())}."]
        });
    }
}
