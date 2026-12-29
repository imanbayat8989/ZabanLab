using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class DatasetValidationRepository : IDatasetValidationRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public DatasetValidationRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<int> GetNextRunNumberAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default)
    {
        var maxRunNumber = await _dbContext.DatasetValidationRuns
            .Where(run => run.DatasetVersionId == datasetVersionId)
            .MaxAsync(run => (int?)run.RunNumber, cancellationToken) ?? 0;

        return checked(maxRunNumber + 1);
    }

    public async Task AddAsync(
        DatasetValidationRun run,
        IReadOnlyList<DatasetValidationIssue> issues,
        CancellationToken cancellationToken = default)
    {
        await _dbContext.DatasetValidationRuns.AddAsync(run, cancellationToken);

        if (issues.Count > 0)
        {
            await _dbContext.DatasetValidationIssues.AddRangeAsync(issues, cancellationToken);
        }

        await DatasetPersistenceHelper.SaveChangesAsync(_dbContext, cancellationToken);
    }

    public Task<DatasetValidationRun?> GetAsync(
        Guid datasetVersionId,
        Guid runId,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetValidationRuns
            .AsNoTracking()
            .FirstOrDefaultAsync(
                run => run.DatasetVersionId == datasetVersionId && run.Id == runId,
                cancellationToken);

    public Task<DatasetValidationRun?> GetLatestAsync(
        Guid datasetVersionId,
        CancellationToken cancellationToken = default) =>
        _dbContext.DatasetValidationRuns
            .AsNoTracking()
            .Where(run => run.DatasetVersionId == datasetVersionId)
            .OrderByDescending(run => run.RunNumber)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<DatasetValidationIssue>> ListIssuesAsync(
        Guid validationRunId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.DatasetValidationIssues
            .AsNoTracking()
            .Where(issue => issue.ValidationRunId == validationRunId)
            .OrderBy(issue => issue.Id)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<DatasetValidationRun> Items, int TotalCount)> ListAsync(
        Guid datasetVersionId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.DatasetValidationRuns
            .AsNoTracking()
            .Where(run => run.DatasetVersionId == datasetVersionId);

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(run => run.RunNumber)
            .ThenByDescending(run => run.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }
}
