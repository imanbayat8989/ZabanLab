using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Projects;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

/// <summary>
/// Runs project workflow operations in one transaction. The locked variant takes a row lock
/// on the project, so membership changes and review submission cannot race each other.
/// </summary>
public sealed class ProjectWorkflowExecutor : IProjectWorkflowExecutor
{
    private readonly ZabanLabDbContext _dbContext;

    public ProjectWorkflowExecutor(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<T> ExecuteWithProjectLockAsync<T>(
        Guid projectId,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            // The project row is locked until commit or rollback. The query lock is taken even
            // when the row is missing; handlers then return the normal not-found result.
            await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM research_projects WHERE \"Id\" = {projectId} AND \"IsDeleted\" = FALSE FOR UPDATE",
                cancellationToken);

            var result = await operation(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    public Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            var result = await operation(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }
}
