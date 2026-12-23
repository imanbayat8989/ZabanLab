using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of the project repository. It is intentionally concrete and small:
/// no generic repository, no extra abstraction layer.
/// </summary>
public sealed class ResearchProjectRepository : IResearchProjectRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public ResearchProjectRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<ResearchProject?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _dbContext.ResearchProjects.FirstOrDefaultAsync(project => project.Id == id, cancellationToken);

    public Task<ResearchProject?> GetByIdIncludingDeletedAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        _dbContext.ResearchProjects
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(project => project.Id == id, cancellationToken);

    public Task<bool> NameExistsForOwnerAsync(
        string name,
        Guid ownerId,
        Guid? excludeProjectId = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = name.Trim().ToLower();

        return _dbContext.ResearchProjects
            .AnyAsync(
                project => project.OwnerId == ownerId &&
                           project.Name.ToLower() == normalized &&
                           (excludeProjectId == null || project.Id != excludeProjectId),
                cancellationToken);
    }

    public async Task<(IReadOnlyList<ResearchProject> Items, int TotalCount)> ListAsync(
        ProjectListFilter filter,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.ResearchProjects.AsNoTracking();

        if (filter.OwnerId is { } ownerId)
        {
            var memberUserId = filter.MemberUserId;

            query = query.Where(project =>
                project.OwnerId == ownerId ||
                (memberUserId != null &&
                 _dbContext.ProjectMembers.Any(member =>
                     member.ProjectId == project.Id && member.UserId == memberUserId)));
        }
        else if (filter.MemberUserId is { } memberOnlyUserId)
        {
            query = query.Where(project =>
                _dbContext.ProjectMembers.Any(member =>
                    member.ProjectId == project.Id && member.UserId == memberOnlyUserId));
        }

        if (filter.Status is { } status)
        {
            query = query.Where(project => project.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim();

            query = query.Where(project => EF.Functions.ILike(project.Name, $"%{search}%"));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        query = (filter.SortBy.ToLowerInvariant(), filter.Descending) switch
        {
            ("name", true) => query.OrderByDescending(project => project.Name),
            ("name", false) => query.OrderBy(project => project.Name),
            ("status", true) => query.OrderByDescending(project => project.Status),
            ("status", false) => query.OrderBy(project => project.Status),
            ("updatedatutc", true) => query.OrderByDescending(project => project.UpdatedAtUtc),
            ("updatedatutc", false) => query.OrderBy(project => project.UpdatedAtUtc),
            (_, true) => query.OrderByDescending(project => project.CreatedAtUtc),
            _ => query.OrderBy(project => project.CreatedAtUtc)
        };

        var items = await query
            .Skip(filter.Skip)
            .Take(filter.PageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<(IReadOnlyList<ResearchProject> Items, int TotalCount)> ListDeletedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.ResearchProjects
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(project => project.IsDeleted);

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(project => project.DeletedAtUtc)
            .ThenByDescending(project => project.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task AddAsync(ResearchProject project, CancellationToken cancellationToken = default)
    {
        await _dbContext.ResearchProjects.AddAsync(project, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(ResearchProject project, CancellationToken cancellationToken = default)
    {
        _dbContext.ResearchProjects.Update(project);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(ResearchProject project, CancellationToken cancellationToken = default)
    {
        // Phase 3 uses soft delete. This method stays for compatibility and writes the soft delete.
        if (!project.IsDeleted)
        {
            project.MarkDeleted(DateTimeOffset.UtcNow, null);
        }

        _dbContext.ResearchProjects.Update(project);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
