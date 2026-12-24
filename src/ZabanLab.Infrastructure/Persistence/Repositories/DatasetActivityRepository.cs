using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class DatasetActivityRepository : IDatasetActivityRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public DatasetActivityRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(
        DatasetActivity activity,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.DatasetActivities.AddAsync(activity, cancellationToken);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }

    public async Task<(IReadOnlyList<DatasetActivity> Items, int TotalCount)> ListAsync(
        Guid datasetId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.DatasetActivities
            .AsNoTracking()
            .Where(activity => activity.DatasetId == datasetId);

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(activity => activity.CreatedAtUtc)
            .ThenByDescending(activity => activity.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }
}
