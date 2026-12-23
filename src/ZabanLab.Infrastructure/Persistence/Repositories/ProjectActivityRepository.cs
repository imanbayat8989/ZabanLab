using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class ProjectActivityRepository : IProjectActivityRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public ProjectActivityRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(ProjectActivity activity, CancellationToken cancellationToken = default)
    {
        await _dbContext.ProjectActivities.AddAsync(activity, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<ProjectActivity> Items, int TotalCount)> ListAsync(
        Guid projectId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.ProjectActivities
            .AsNoTracking()
            .Where(activity => activity.ProjectId == projectId);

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
