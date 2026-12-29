using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class DatasetDocumentRepository : IDatasetDocumentRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public DatasetDocumentRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<DatasetDocument?> GetByIdAsync(
        Guid datasetVersionId,
        Guid documentId,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetDocuments.FirstOrDefaultAsync(
            document => document.DatasetVersionId == datasetVersionId && document.Id == documentId,
            cancellationToken);

    public async Task<IReadOnlyList<DatasetDocument>> ListByVersionAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.DatasetDocuments
            .AsNoTracking()
            .Where(document => document.DatasetVersionId == datasetVersionId)
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DatasetDocumentSnapshot>> ListSnapshotsAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.DatasetDocuments
            .AsNoTracking()
            .Where(document => document.DatasetVersionId == datasetVersionId)
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .Select(document => new DatasetDocumentSnapshot(document.Id, document.TextHash))
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<DatasetDocument> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        string? search,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.DatasetDocuments
            .AsNoTracking()
            .Where(document => document.DatasetVersionId == datasetVersionId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();

            query = query.Where(document =>
                (document.ExternalId != null &&
                 EF.Functions.ILike(document.ExternalId, $"%{term}%")) ||
                (document.Title != null &&
                 EF.Functions.ILike(document.Title, $"%{term}%")));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderBy(document => document.CreatedAtUtc)
            .ThenBy(document => document.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public Task<bool> ExternalIdExistsAsync(
        Guid datasetVersionId,
        string externalId,
        Guid? excludeDocumentId = null,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetDocuments.AnyAsync(
            document =>
                document.DatasetVersionId == datasetVersionId &&
                document.ExternalId == externalId &&
                (excludeDocumentId == null || document.Id != excludeDocumentId),
            cancellationToken);

    public async Task AddRangeAsync(
        IReadOnlyList<DatasetDocument> documents,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.DatasetDocuments.AddRangeAsync(documents, cancellationToken);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }

    public async Task UpdateAsync(
        DatasetDocument document,
        CancellationToken cancellationToken = default)
    {
        _dbContext.DatasetDocuments.Update(document);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }

    public async Task RemoveAsync(
        DatasetDocument document,
        CancellationToken cancellationToken = default)
    {
        _dbContext.DatasetDocuments.Remove(document);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }
}
