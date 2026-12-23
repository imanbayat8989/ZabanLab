using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// Membership of one user in one research project. The Owner row comes from project
/// creation and cannot be changed or removed.
/// </summary>
public sealed class ProjectMember : AuditableEntity
{
    private ProjectMember()
    {
    }

    private ProjectMember(Guid projectId, Guid userId, ProjectRole role)
    {
        ProjectId = projectId;
        UserId = userId;
        Role = role;
    }

    public Guid ProjectId { get; private set; }

    public Guid UserId { get; private set; }

    public ProjectRole Role { get; private set; }

    public static ProjectMember Create(Guid projectId, Guid userId, ProjectRole role)
    {
        if (projectId == Guid.Empty)
        {
            throw new DomainValidationException("A membership must belong to a project.");
        }

        if (userId == Guid.Empty)
        {
            throw new DomainValidationException("A membership must belong to a user.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new DomainValidationException("Unknown project role.");
        }

        return new ProjectMember(projectId, userId, role);
    }

    public void ChangeRole(ProjectRole role)
    {
        if (Role == ProjectRole.Owner)
        {
            throw new DomainException("The project owner role cannot be changed.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new DomainValidationException("Unknown project role.");
        }

        if (role == ProjectRole.Owner)
        {
            throw new DomainException("A project member cannot be changed to the owner role.");
        }

        Role = role;
    }
}
