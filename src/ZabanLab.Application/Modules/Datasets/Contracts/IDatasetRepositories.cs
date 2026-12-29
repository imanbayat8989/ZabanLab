using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Contracts;

/// <summary>
/// Persistence contract for datasets. Implemented with EF Core in Infrastructure.
/// </summary>
public interface IDatasetRepository
{
    Task<Dataset?> GetByIdAsync(
        Guid projectId,
        Guid datasetId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a dataset even when it or its parent project is soft deleted.
    /// Used only by administrator audit paths.
    /// </summary>
    Task<Dataset?> GetByIdIncludingDeletedAsync(
        Guid projectId,
        Guid datasetId,
        CancellationToken cancellationToken = default);

    Task<bool> NameExistsAsync(
        Guid projectId,
        string name,
        Guid? excludeDatasetId = null,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<Dataset> Items, int TotalCount)> ListAsync(
        DatasetListFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists datasets whose own soft-delete flag is true. Datasets hidden only by a
    /// soft-deleted project are excluded, as required by the administrator audit rules.
    /// </summary>
    Task<(IReadOnlyList<Dataset> Items, int TotalCount)> ListDeletedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task AddAsync(Dataset dataset, CancellationToken cancellationToken = default);

    Task UpdateAsync(Dataset dataset, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persistence contract for dataset versions.
/// </summary>
public interface IDatasetVersionRepository
{
    Task<DatasetVersion?> GetByNumberAsync(
        Guid datasetId,
        int versionNumber,
        CancellationToken cancellationToken = default);

    Task<DatasetVersion?> GetDraftAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default);

    Task<DatasetVersion?> GetLatestPublishedAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default);

    Task<bool> HasDraftAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<DatasetVersion> Items, int TotalCount)> ListAsync(
        DatasetVersionListFilter filter,
        CancellationToken cancellationToken = default);

    Task<DatasetVersionNumbers> GetVersionNumbersAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default);

    Task<DatasetVersionStatistics> GetStatisticsAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default);

    Task AddAsync(DatasetVersion version, CancellationToken cancellationToken = default);

    Task UpdateAsync(DatasetVersion version, CancellationToken cancellationToken = default);
}

/// <summary>
/// Lightweight immutable identity of one document for analysis input snapshots.
/// </summary>
public sealed record DatasetDocumentSnapshot(Guid DocumentId, string TextHash);

/// <summary>
/// Persistence contract for documents inside a dataset version.
/// </summary>
public interface IDatasetDocumentRepository
{
    Task<DatasetDocument?> GetByIdAsync(
        Guid datasetVersionId,
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DatasetDocument>> ListByVersionAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DatasetDocumentSnapshot>> ListSnapshotsAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<DatasetDocument> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken = default);

    Task<bool> ExternalIdExistsAsync(
        Guid datasetVersionId,
        string externalId,
        Guid? excludeDocumentId = null,
        CancellationToken cancellationToken = default);

    Task AddRangeAsync(
        IReadOnlyList<DatasetDocument> documents,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(DatasetDocument document, CancellationToken cancellationToken = default);

    Task RemoveAsync(DatasetDocument document, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persistence contract for source-asset metadata. File bytes live behind IFileStorage.
/// </summary>
public interface IDatasetAssetRepository
{
    Task<DatasetAsset?> GetByIdAsync(
        Guid datasetVersionId,
        Guid assetId,
        CancellationToken cancellationToken = default);

    Task<int?> GetVersionNumberAsync(
        Guid datasetId,
        Guid assetId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DatasetAsset>> ListByVersionAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<DatasetAsset> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task AddAsync(DatasetAsset asset, CancellationToken cancellationToken = default);

    Task RemoveAsync(DatasetAsset asset, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persistence contract for immutable validation runs and their issue snapshots.
/// </summary>
public interface IDatasetValidationRepository
{
    Task<int> GetNextRunNumberAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        DatasetValidationRun run,
        IReadOnlyList<DatasetValidationIssue> issues,
        CancellationToken cancellationToken = default);

    Task<DatasetValidationRun?> GetAsync(
        Guid datasetVersionId,
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<DatasetValidationRun?> GetLatestAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DatasetValidationIssue>> ListIssuesAsync(
        Guid validationRunId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<DatasetValidationRun> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Persistence contract for the append-only dataset activity history.
/// </summary>
public interface IDatasetActivityRepository
{
    Task AddAsync(DatasetActivity activity, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<DatasetActivity> Items, int TotalCount)> ListAsync(
        Guid datasetId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
}
