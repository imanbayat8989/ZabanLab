namespace ZabanLab.Domain.Modules.Projects;

public enum ProjectActivityType
{
    ProjectCreated = 0,
    ProjectUpdated = 1,
    StatusChanged = 2,
    MemberAdded = 3,
    MemberRoleChanged = 4,
    MemberRemoved = 5,
    SubmittedForReview = 6,
    ReviewApproved = 7,
    ReviewChangesRequested = 8,
    ReviewWithdrawn = 9,
    ProjectDeleted = 10
}
