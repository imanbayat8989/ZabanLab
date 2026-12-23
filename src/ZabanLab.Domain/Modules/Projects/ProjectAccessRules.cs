namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// Resource-level rules for a single research project. Role checks are not enough:
/// a researcher may only change the projects that they own.
/// </summary>
public static class ProjectAccessRules
{
    /// <summary>
    /// Administrators see every project. Reviewers read every project, because their job is
    /// to review research. Everyone else sees only the projects that they own.
    /// </summary>
    public static bool CanView(ResearchProject project, Guid userId, bool isAdministrator, bool isReviewer) =>
        isAdministrator || isReviewer || project.OwnerId == userId;

    /// <summary>
    /// Reviewers cannot change a project. Only the owner and administrators can.
    /// </summary>
    public static bool CanEdit(ResearchProject project, Guid userId, bool isAdministrator) =>
        isAdministrator || project.OwnerId == userId;

    public static bool CanDelete(ResearchProject project, Guid userId, bool isAdministrator) =>
        isAdministrator || project.OwnerId == userId;
}
