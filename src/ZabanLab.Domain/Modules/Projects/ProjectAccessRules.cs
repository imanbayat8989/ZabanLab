namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// Resource-level rules for a single research project. Role checks are not enough:
/// a researcher may only change the projects that they own or collaborate on.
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

    /// <summary>
    /// View access that also includes project members.
    /// </summary>
    public static bool CanView(
        ResearchProject project,
        Guid userId,
        bool isAdministrator,
        bool isReviewer,
        ProjectRole? membershipRole) =>
        CanView(project, userId, isAdministrator, isReviewer) || membershipRole is not null;

    /// <summary>
    /// Edit access that also allows project collaborators.
    /// </summary>
    public static bool CanEdit(
        ResearchProject project,
        Guid userId,
        bool isAdministrator,
        ProjectRole? membershipRole) =>
        CanEdit(project, userId, isAdministrator) || membershipRole == ProjectRole.Collaborator;

    /// <summary>
    /// Fine-grained permission check for collaboration and review actions.
    /// The caller is responsible for loading the membership row of the user.
    /// </summary>
    public static bool HasPermission(
        ResearchProject project,
        Guid userId,
        bool isAdministrator,
        bool isGlobalReviewer,
        ProjectRole? membershipRole,
        ProjectPermission permission)
    {
        var effectiveRole = project.OwnerId == userId ? ProjectRole.Owner : membershipRole;

        if (permission == ProjectPermission.ConductReview)
        {
            // Administrator status is not enough. The caller must be an active global
            // Reviewer and a project Reviewer member. The handler also checks the assignment.
            return isGlobalReviewer && effectiveRole == ProjectRole.Reviewer;
        }

        if (isAdministrator)
        {
            return true;
        }

        return effectiveRole switch
        {
            ProjectRole.Owner => permission is
                ProjectPermission.View or
                ProjectPermission.EditContent or
                ProjectPermission.Delete or
                ProjectPermission.ManageMembers or
                ProjectPermission.ManageLifecycle or
                ProjectPermission.ViewMembers or
                ProjectPermission.ViewActivity or
                ProjectPermission.ViewReviews,
            ProjectRole.Collaborator => permission is
                ProjectPermission.View or
                ProjectPermission.EditContent or
                ProjectPermission.ViewMembers or
                ProjectPermission.ViewActivity,
            ProjectRole.Reviewer => permission is
                ProjectPermission.View or
                ProjectPermission.ViewMembers or
                ProjectPermission.ViewActivity or
                ProjectPermission.ViewReviews,
            ProjectRole.Viewer => permission is
                ProjectPermission.View or
                ProjectPermission.ViewMembers or
                ProjectPermission.ViewActivity,
            _ => permission == ProjectPermission.View && isGlobalReviewer
        };
    }
}
