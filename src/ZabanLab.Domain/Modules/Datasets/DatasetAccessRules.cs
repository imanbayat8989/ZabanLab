using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Pure dataset resource rules. The caller resolves the project role first.
/// Global Reviewer status alone never grants dataset access and is not an input here.
/// </summary>
public static class DatasetAccessRules
{
    /// <summary>
    /// Dataset writes are allowed only while the parent project permits content edits.
    /// </summary>
    public static bool CanWriteInProjectStatus(ProjectStatus status) =>
        Enum.IsDefined(status) &&
        status is ProjectStatus.Draft or ProjectStatus.Active or ProjectStatus.ChangesRequested;

    /// <summary>
    /// Analysis of a Published version is allowed for editable project states and for
    /// Archived projects because it is read-only with respect to dataset content.
    /// UnderReview and Approved freeze project writes until the review cycle ends.
    /// Soft-deleted projects never permit new analysis runs.
    /// </summary>
    public static bool CanCreateAnalysisInProjectStatus(ProjectStatus status) =>
        Enum.IsDefined(status) &&
        status is ProjectStatus.Draft or ProjectStatus.Active or ProjectStatus.ChangesRequested or ProjectStatus.Archived;

    /// <summary>
    /// Published versions are readable by every project member. Draft and Discarded
    /// versions are readable only by Owner, Collaborator, project Reviewer and Admin.
    /// </summary>
    public static bool CanReadVersion(
        DatasetVersionStatus status,
        ProjectRole? role,
        bool isAdministrator)
    {
        if (!Enum.IsDefined(status))
        {
            return false;
        }

        if (isAdministrator)
        {
            return true;
        }

        if (role is null)
        {
            return false;
        }

        if (status == DatasetVersionStatus.Published)
        {
            return role is
                ProjectRole.Owner or
                ProjectRole.Collaborator or
                ProjectRole.Reviewer or
                ProjectRole.Viewer;
        }

        return role is
            ProjectRole.Owner or
            ProjectRole.Collaborator or
            ProjectRole.Reviewer;
    }

    /// <summary>
    /// Checks one operation for the effective actor: an administrator flag plus a resolved
    /// project role (or null for a non-member).
    /// </summary>
    public static bool HasPermission(
        ProjectRole? role,
        bool isAdministrator,
        DatasetOperation operation)
    {
        if (!Enum.IsDefined(operation))
        {
            return false;
        }

        if (isAdministrator)
        {
            return true;
        }

        if (role is null)
        {
            return false;
        }

        return role.Value switch
        {
            ProjectRole.Owner => operation != DatasetOperation.AdminAudit,
            ProjectRole.Collaborator => IsCollaboratorOperation(operation),
            ProjectRole.Reviewer => IsReadOperation(operation),
            ProjectRole.Viewer => IsViewerOperation(operation),
            _ => false
        };
    }

    /// <summary>
    /// True for operations that change stored dataset or version content/state.
    /// </summary>
    public static bool IsWriteOperation(DatasetOperation operation) =>
        Enum.IsDefined(operation) &&
        operation is
            DatasetOperation.CreateDataset or
            DatasetOperation.UpdateDatasetMetadata or
            DatasetOperation.CreateVersion or
            DatasetOperation.UpdateDraftVersionMetadata or
            DatasetOperation.AddDocument or
            DatasetOperation.UpdateDocument or
            DatasetOperation.RemoveDocument or
            DatasetOperation.UploadAsset or
            DatasetOperation.RemoveAsset or
            DatasetOperation.RunValidation or
            DatasetOperation.DiscardVersion or
            DatasetOperation.PublishVersion or
            DatasetOperation.DeprecateDataset or
            DatasetOperation.ArchiveDataset or
            DatasetOperation.DeleteDataset or
            DatasetOperation.CreateAnalysis;

    private static bool IsCollaboratorOperation(DatasetOperation operation) =>
        IsReadOperation(operation) ||
        operation is
            DatasetOperation.CreateDataset or
            DatasetOperation.UpdateDatasetMetadata or
            DatasetOperation.CreateVersion or
            DatasetOperation.UpdateDraftVersionMetadata or
            DatasetOperation.AddDocument or
            DatasetOperation.UpdateDocument or
            DatasetOperation.RemoveDocument or
            DatasetOperation.UploadAsset or
            DatasetOperation.RemoveAsset or
            DatasetOperation.RunValidation or
            DatasetOperation.DiscardVersion or
            DatasetOperation.CreateAnalysis;

    private static bool IsReadOperation(DatasetOperation operation) =>
        operation is
            DatasetOperation.ViewDataset or
            DatasetOperation.ViewActivity or
            DatasetOperation.ViewDraftVersion or
            DatasetOperation.ViewPublishedVersion or
            DatasetOperation.ViewDraftValidation or
            DatasetOperation.ViewPublishedValidation or
            DatasetOperation.ViewDraftDocuments or
            DatasetOperation.ViewPublishedDocuments or
            DatasetOperation.ViewDraftAssets or
            DatasetOperation.ViewPublishedAssets or
            DatasetOperation.ViewAnalysis;

    private static bool IsViewerOperation(DatasetOperation operation) =>
        operation is
            DatasetOperation.ViewDataset or
            DatasetOperation.ViewActivity or
            DatasetOperation.ViewPublishedVersion or
            DatasetOperation.ViewPublishedValidation or
            DatasetOperation.ViewPublishedDocuments or
            DatasetOperation.ViewPublishedAssets or
            DatasetOperation.ViewAnalysis;
}
