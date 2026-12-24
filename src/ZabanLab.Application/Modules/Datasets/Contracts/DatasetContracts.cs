using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Contracts;

/// <summary>
/// Query parameters for listing datasets inside one project.
/// </summary>
public sealed record DatasetListFilter(
    Guid ProjectId,
    int Page,
    int PageSize,
    DatasetStatus? Status,
    string? Search,
    string SortBy,
    bool Descending,
    bool IncludeDeleted)
{
    public int Skip => (Page - 1) * PageSize;
}

/// <summary>
/// Version numbers shown on a dataset DTO. They are projections of dataset_versions rows.
/// </summary>
public sealed record DatasetVersionNumbers(
    int? DraftVersionNumber,
    int? LatestPublishedVersionNumber);

/// <summary>
/// Query parameters for listing versions of one dataset.
/// </summary>
public sealed record DatasetVersionListFilter(
    Guid DatasetId,
    DatasetVersionStatus? Status,
    IReadOnlySet<DatasetVersionStatus> VisibleStatuses,
    int Page,
    int PageSize)
{
    public int Skip => (Page - 1) * PageSize;
}

/// <summary>
/// Live projection counts for one version. They are not stored as counters.
/// </summary>
public sealed record DatasetVersionStatistics(
    int DocumentCount,
    int AssetCount,
    long TotalCharacterCount);
