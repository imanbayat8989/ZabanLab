using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class DatasetRepository : IDatasetRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public DatasetRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<Dataset?> GetByIdAsync(
        Guid projectId,
        Guid datasetId,
        CancellationToken cancellationToken = default)
    {
        var query =
            from dataset in _dbContext.Datasets
            join project in _dbContext.ResearchProjects on dataset.ProjectId equals project.Id
            where dataset.ProjectId == projectId &&
                  dataset.Id == datasetId &&
                  !dataset.IsDeleted &&
                  !project.IsDeleted
            select dataset;

        return await query.FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Dataset?> GetByIdIncludingDeletedAsync(
        Guid projectId,
        Guid datasetId,
        CancellationToken cancellationToken = default) =>
        _dbContext.Datasets
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                dataset => dataset.ProjectId == projectId && dataset.Id == datasetId,
                cancellationToken);

    public Task<bool> NameExistsAsync(
        Guid projectId,
        string name,
        Guid? excludeDatasetId = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = name.Trim().ToLowerInvariant();

        return _dbContext.Datasets.AnyAsync(
            dataset =>
                dataset.ProjectId == projectId &&
                dataset.Name.ToLower() == normalized &&
                (excludeDatasetId == null || dataset.Id != excludeDatasetId),
            cancellationToken);
    }

    public async Task<(IReadOnlyList<Dataset> Items, int TotalCount)> ListAsync(
        DatasetListFilter filter,
        CancellationToken cancellationToken = default)
    {
        IQueryable<Dataset> query;

        if (filter.IncludeDeleted)
        {
            // Administrator audit view: includes soft-deleted datasets and datasets
            // hidden because their project is soft deleted.
            query =
                from dataset in _dbContext.Datasets.IgnoreQueryFilters()
                join project in _dbContext.ResearchProjects.IgnoreQueryFilters()
                    on dataset.ProjectId equals project.Id
                where dataset.ProjectId == filter.ProjectId
                select dataset;
        }
        else
        {
            query =
                from dataset in _dbContext.Datasets
                join project in _dbContext.ResearchProjects on dataset.ProjectId equals project.Id
                where dataset.ProjectId == filter.ProjectId &&
                      !dataset.IsDeleted &&
                      !project.IsDeleted
                select dataset;
        }

        query = query.AsNoTracking();

        if (filter.Status is { } status)
        {
            query = query.Where(dataset => dataset.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim();

            query = query.Where(dataset =>
                EF.Functions.ILike(dataset.Name, $"%{search}%") ||
                (dataset.Description != null &&
                 EF.Functions.ILike(dataset.Description, $"%{search}%")));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        query = (filter.SortBy.ToLowerInvariant(), filter.Descending) switch
        {
            ("name", true) => query.OrderByDescending(dataset => dataset.Name)
                .ThenByDescending(dataset => dataset.Id),
            ("name", false) => query.OrderBy(dataset => dataset.Name)
                .ThenBy(dataset => dataset.Id),
            ("status", true) => query.OrderByDescending(dataset => dataset.Status)
                .ThenByDescending(dataset => dataset.Id),
            ("status", false) => query.OrderBy(dataset => dataset.Status)
                .ThenBy(dataset => dataset.Id),
            ("updatedatutc", true) => query.OrderByDescending(dataset => dataset.UpdatedAtUtc)
                .ThenByDescending(dataset => dataset.Id),
            ("updatedatutc", false) => query.OrderBy(dataset => dataset.UpdatedAtUtc)
                .ThenBy(dataset => dataset.Id),
            ("latestversionnumber", true) => query
                .OrderByDescending(dataset => dataset.LatestVersionNumber)
                .ThenByDescending(dataset => dataset.Id),
            ("latestversionnumber", false) => query
                .OrderBy(dataset => dataset.LatestVersionNumber)
                .ThenBy(dataset => dataset.Id),
            (_, true) => query.OrderByDescending(dataset => dataset.CreatedAtUtc)
                .ThenByDescending(dataset => dataset.Id),
            _ => query.OrderBy(dataset => dataset.CreatedAtUtc)
                .ThenBy(dataset => dataset.Id)
        };

        var items = await query
            .Skip(filter.Skip)
            .Take(filter.PageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<(IReadOnlyList<Dataset> Items, int TotalCount)> ListDeletedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        // Only datasets with their own IsDeleted flag. Datasets hidden only by a
        // soft-deleted project are excluded from this list.
        var query =
            from dataset in _dbContext.Datasets.IgnoreQueryFilters()
            join project in _dbContext.ResearchProjects.IgnoreQueryFilters()
                on dataset.ProjectId equals project.Id
            where dataset.IsDeleted && !project.IsDeleted
            select dataset;

        query = query.AsNoTracking();

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(dataset => dataset.DeletedAtUtc)
            .ThenByDescending(dataset => dataset.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task AddAsync(Dataset dataset, CancellationToken cancellationToken = default)
    {
        await _dbContext.Datasets.AddAsync(dataset, cancellationToken);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }

    public async Task UpdateAsync(Dataset dataset, CancellationToken cancellationToken = default)
    {
        _dbContext.Datasets.Update(dataset);
        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }
}
