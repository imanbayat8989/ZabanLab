using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class ProjectMemberRepository : IProjectMemberRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public ProjectMemberRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ProjectMember>> ListByProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.ProjectMembers
            .AsNoTracking()
            .Where(member => member.ProjectId == projectId)
            .ToListAsync(cancellationToken);

    public Task<ProjectMember?> GetAsync(
        Guid projectId,
        Guid userId,
        CancellationToken cancellationToken = default) =>
        _dbContext.ProjectMembers
            .FirstOrDefaultAsync(
                member => member.ProjectId == projectId && member.UserId == userId,
                cancellationToken);

    public async Task AddAsync(ProjectMember member, CancellationToken cancellationToken = default)
    {
        await _dbContext.ProjectMembers.AddAsync(member, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(ProjectMember member, CancellationToken cancellationToken = default)
    {
        _dbContext.ProjectMembers.Update(member);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(ProjectMember member, CancellationToken cancellationToken = default)
    {
        _dbContext.ProjectMembers.Remove(member);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
