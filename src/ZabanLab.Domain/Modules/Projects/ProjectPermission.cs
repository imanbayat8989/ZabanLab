namespace ZabanLab.Domain.Modules.Projects;

/// <summary>
/// Actions that project access rules can allow or deny.
/// </summary>
public enum ProjectPermission
{
    View = 0,
    EditContent = 1,
    Delete = 2,
    ManageMembers = 3,
    ManageLifecycle = 4,
    ViewMembers = 5,
    ViewActivity = 6,
    ViewReviews = 7,
    ConductReview = 8
}
