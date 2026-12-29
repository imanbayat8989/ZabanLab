using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class DatasetAssetRepository : IDatasetAssetRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public DatasetAssetRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<DatasetAsset?> GetByIdAsync(
        Guid datasetVersionId,
        Guid assetId,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetAssets.FirstOrDefaultAsync(
            asset => asset.DatasetVersionId == datasetVersionId && asset.Id == assetId,
            cancellationToken);

    public Task<int?> GetVersionNumberAsync(
        Guid datasetId,
        Guid assetId,
        CancellationToken cancellationToken = default) =>
        (from asset in _dbContext.DatasetAssets
         join version in _dbContext.DatasetVersions on asset.DatasetVersionId equals version.Id
         where asset.Id == assetId && version.DatasetId == datasetId
         select (int?)version.VersionNumber).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<DatasetAsset>> ListByVersionAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.DatasetAssets
            .AsNoTracking()
            .Where(asset => asset.DatasetVersionId == datasetVersionId)
            .OrderBy(asset => asset.CreatedAtUtc)
            .ThenBy(asset => asset.Id)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<DatasetAsset> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.DatasetAssets
            .AsNoTracking()
            .Where(asset => asset.DatasetVersionId == datasetVersionId);

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderBy(asset => asset.CreatedAtUtc)
            .ThenBy(asset => asset.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task AddAsync(DatasetAsset asset, CancellationToken cancellationToken = default)
    {
        await _dbContext.DatasetAssets.AddAsync(asset, cancellationToken);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }

    public async Task RemoveAsync(DatasetAsset asset, CancellationToken cancellationToken = default)
    {
        _dbContext.DatasetAssets.Remove(asset);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }
}
