using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class DatasetVersionRepository : IDatasetVersionRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public DatasetVersionRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<DatasetVersion?> GetByNumberAsync(
        Guid datasetId,
        int versionNumber,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetVersions.FirstOrDefaultAsync(
            version => version.DatasetId == datasetId && version.VersionNumber == versionNumber,
            cancellationToken);

    public Task<DatasetVersion?> GetDraftAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetVersions.FirstOrDefaultAsync(
            version => version.DatasetId == datasetId &&
                       version.Status == DatasetVersionStatus.Draft,
            cancellationToken);

    public Task<DatasetVersion?> GetLatestPublishedAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetVersions
            .Where(version =>
                version.DatasetId == datasetId &&
                version.Status == DatasetVersionStatus.Published)
            .OrderByDescending(version => version.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> HasDraftAsync(Guid datasetId, CancellationToken cancellationToken = default) =>
        _dbContext.DatasetVersions.AnyAsync(
            version => version.DatasetId == datasetId &&
                       version.Status == DatasetVersionStatus.Draft,
            cancellationToken);

    public async Task<(IReadOnlyList<DatasetVersion> Items, int TotalCount)> ListAsync(
        DatasetVersionListFilter filter,
        CancellationToken cancellationToken = default)
    {
        var visibleStatuses = filter.VisibleStatuses.ToArray();

        var query = _dbContext.DatasetVersions
            .AsNoTracking()
            .Where(version =>
                version.DatasetId == filter.DatasetId &&
                visibleStatuses.Contains(version.Status));

        if (filter.Status is { } status)
        {
            query = query.Where(version => version.Status == status);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(version => version.VersionNumber)
            .ThenByDescending(version => version.Id)
            .Skip(filter.Skip)
            .Take(filter.PageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<DatasetVersionNumbers> GetVersionNumbersAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default)
    {
        var versions = await _dbContext.DatasetVersions
            .AsNoTracking()
            .Where(version => version.DatasetId == datasetId)
            .Select(version => new { version.VersionNumber, version.Status })
            .ToListAsync(cancellationToken);

        var draft = versions
            .Where(version => version.Status == DatasetVersionStatus.Draft)
            .OrderByDescending(version => version.VersionNumber)
            .Select(version => (int?)version.VersionNumber)
            .FirstOrDefault();

        var published = versions
            .Where(version => version.Status == DatasetVersionStatus.Published)
            .OrderByDescending(version => version.VersionNumber)
            .Select(version => (int?)version.VersionNumber)
            .FirstOrDefault();

        return new DatasetVersionNumbers(draft, published);
    }

    public async Task<DatasetVersionStatistics> GetStatisticsAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default)
    {
        var documentStats = await _dbContext.DatasetDocuments
            .AsNoTracking()
            .Where(document => document.DatasetVersionId == datasetVersionId)
            .GroupBy(document => document.DatasetVersionId)
            .Select(group => new
            {
                Count = group.Count(),
                TotalCharacters = group.Sum(document => (long)document.CharacterCount)
            })
            .FirstOrDefaultAsync(cancellationToken);

        var assetCount = await _dbContext.DatasetAssets
            .AsNoTracking()
            .CountAsync(asset => asset.DatasetVersionId == datasetVersionId, cancellationToken);

        return new DatasetVersionStatistics(
            documentStats?.Count ?? 0,
            assetCount,
            documentStats?.TotalCharacters ?? 0);
    }

    public async Task AddAsync(DatasetVersion version, CancellationToken cancellationToken = default)
    {
        await _dbContext.DatasetVersions.AddAsync(version, cancellationToken);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }

    public async Task UpdateAsync(DatasetVersion version, CancellationToken cancellationToken = default)
    {
        _dbContext.DatasetVersions.Update(version);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }
}
