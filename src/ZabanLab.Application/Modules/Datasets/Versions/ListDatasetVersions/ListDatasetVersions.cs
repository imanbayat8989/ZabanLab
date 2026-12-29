using FluentValidation;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Common.Messaging;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Shared.Contracts;

namespace ZabanLab.Application.Modules.Datasets.Versions.ListDatasetVersions;

public sealed record ListDatasetVersionsQuery(
    Guid ProjectId,
    Guid DatasetId,
    int Page = 1,
    int PageSize = 20,
    string? Status = null,
    bool IncludeDeleted = false) : IQuery<PagedResult<DatasetVersionDto>>;

public sealed class ListDatasetVersionsQueryValidator : AbstractValidator<ListDatasetVersionsQuery>
{
    public ListDatasetVersionsQueryValidator()
    {
        RuleFor(query => query.ProjectId)
            .NotEmpty().WithMessage("A project identifier is required.");

        RuleFor(query => query.DatasetId)
            .NotEmpty().WithMessage("A dataset identifier is required.");

        RuleFor(query => query.Page)
            .GreaterThanOrEqualTo(1).WithMessage("The page number must be at least 1.");

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100).WithMessage("The page size must be between 1 and 100.");

        RuleFor(query => query.Status)
            .Must(status => string.IsNullOrWhiteSpace(status) ||
                            (Enum.TryParse<DatasetVersionStatus>(status, true, out var parsed) &&
                             Enum.IsDefined(parsed)))
            .WithMessage(
                $"The status must be one of: {string.Join(", ", Enum.GetNames<DatasetVersionStatus>())}.");
    }
}

public sealed class ListDatasetVersionsQueryHandler
    : IRequestHandler<ListDatasetVersionsQuery, PagedResult<DatasetVersionDto>>
{
    private readonly IDatasetRepository _datasets;
    private readonly IDatasetVersionRepository _versions;
    private readonly IResearchProjectRepository _projects;
    private readonly IProjectMemberRepository _members;
    private readonly ICurrentUser _currentUser;

    public ListDatasetVersionsQueryHandler(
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

    public async Task<PagedResult<DatasetVersionDto>> Handle(
        ListDatasetVersionsQuery request,
        CancellationToken cancellationToken)
    {
        var userId = DatasetAuthorization.RequireAuthenticatedUser(_currentUser);

        var (_, dataset, caller) = await DatasetAuthorization.LoadDatasetAsync(
            request.ProjectId,
            request.DatasetId,
            request.IncludeDeleted,
            DatasetOperation.ViewDataset,
            "You are not allowed to read the versions of this dataset.",
            _projects,
            _datasets,
            _members,
            _currentUser,
            userId,
            cancellationToken);

        var status = ParseStatus(request.Status);
        var visibleStatuses = DatasetAuthorization.GetVisibleVersionStatuses(caller);
        var filter = new DatasetVersionListFilter(
            dataset.Id,
            status,
            visibleStatuses,
            request.Page,
            request.PageSize);

        var (items, totalCount) = await _versions.ListAsync(filter, cancellationToken);
        var dtos = new List<DatasetVersionDto>(items.Count);

        foreach (var version in items)
        {
            var statistics = await _versions.GetStatisticsAsync(version.Id, cancellationToken);
            dtos.Add(version.ToDto(statistics));
        }

        return new PagedResult<DatasetVersionDto>(
            dtos,
            request.Page,
            request.PageSize,
            totalCount);
    }

    private static DatasetVersionStatus? ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Enum.TryParse<DatasetVersionStatus>(value, true, out var status) &&
            Enum.IsDefined(status))
        {
            return status;
        }

        throw new RequestValidationException(new Dictionary<string, string[]>
        {
            ["Status"] =
            [
                $"The status must be one of: {string.Join(", ", Enum.GetNames<DatasetVersionStatus>())}."
            ]
        });
    }
}
