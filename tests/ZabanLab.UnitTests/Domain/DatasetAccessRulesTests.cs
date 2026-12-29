using System.Reflection;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.UnitTests.Domain;

public sealed class DatasetAccessRulesTests
{
    private static readonly DatasetOperation[] ReadOperations =
    [
        DatasetOperation.ViewDataset,
        DatasetOperation.ViewActivity,
        DatasetOperation.ViewDraftVersion,
        DatasetOperation.ViewPublishedVersion,
        DatasetOperation.ViewDraftValidation,
        DatasetOperation.ViewPublishedValidation,
        DatasetOperation.ViewDraftDocuments,
        DatasetOperation.ViewPublishedDocuments,
        DatasetOperation.ViewDraftAssets,
        DatasetOperation.ViewPublishedAssets,
        DatasetOperation.ViewAnalysis
    ];

    private static readonly DatasetOperation[] CollaboratorWriteOperations =
    [
        DatasetOperation.CreateDataset,
        DatasetOperation.UpdateDatasetMetadata,
        DatasetOperation.CreateVersion,
        DatasetOperation.UpdateDraftVersionMetadata,
        DatasetOperation.AddDocument,
        DatasetOperation.UpdateDocument,
        DatasetOperation.RemoveDocument,
        DatasetOperation.UploadAsset,
        DatasetOperation.RemoveAsset,
        DatasetOperation.RunValidation,
        DatasetOperation.DiscardVersion,
        DatasetOperation.CreateAnalysis
    ];

    private static readonly DatasetOperation[] OwnerOnlyOperations =
    [
        DatasetOperation.PublishVersion,
        DatasetOperation.DeprecateDataset,
        DatasetOperation.ArchiveDataset,
        DatasetOperation.DeleteDataset
    ];

    private static readonly DatasetOperation[] AllWriteOperations =
    [
        DatasetOperation.CreateDataset,
        DatasetOperation.UpdateDatasetMetadata,
        DatasetOperation.CreateVersion,
        DatasetOperation.UpdateDraftVersionMetadata,
        DatasetOperation.AddDocument,
        DatasetOperation.UpdateDocument,
        DatasetOperation.RemoveDocument,
        DatasetOperation.UploadAsset,
        DatasetOperation.RemoveAsset,
        DatasetOperation.RunValidation,
        DatasetOperation.DiscardVersion,
        DatasetOperation.PublishVersion,
        DatasetOperation.DeprecateDataset,
        DatasetOperation.ArchiveDataset,
        DatasetOperation.DeleteDataset,
        DatasetOperation.CreateAnalysis
    ];

    private static readonly DatasetOperation[] ViewerOperations =
    [
        DatasetOperation.ViewDataset,
        DatasetOperation.ViewActivity,
        DatasetOperation.ViewPublishedVersion,
        DatasetOperation.ViewPublishedValidation,
        DatasetOperation.ViewPublishedDocuments,
        DatasetOperation.ViewPublishedAssets,
        DatasetOperation.ViewAnalysis
    ];

    private static readonly DatasetOperation[] AllOperations =
    [
        .. Enum.GetValues<DatasetOperation>()
    ];

    [Fact]
    public void HasPermission_AdministratorGetsEveryOperationIncludingAudit()
    {
        foreach (var operation in AllOperations)
        {
            Assert.True(DatasetAccessRules.HasPermission(null, true, operation));
            Assert.True(DatasetAccessRules.HasPermission(ProjectRole.Viewer, true, operation));
        }

        Assert.False(DatasetAccessRules.HasPermission(null, true, (DatasetOperation)999));
    }

    [Fact]
    public void HasPermission_OwnerGetsEveryOperationExceptAdministratorAudit()
    {
        foreach (var operation in AllOperations)
        {
            Assert.Equal(
                operation != DatasetOperation.AdminAudit,
                DatasetAccessRules.HasPermission(ProjectRole.Owner, false, operation));
        }
    }

    [Fact]
    public void HasPermission_CollaboratorCanReadAndEditContentButCannotPublishOrManageLifecycle()
    {
        foreach (var operation in AllOperations)
        {
            var expected = ReadOperations.Contains(operation) || CollaboratorWriteOperations.Contains(operation);

            Assert.Equal(
                expected,
                DatasetAccessRules.HasPermission(ProjectRole.Collaborator, false, operation));
        }

        Assert.False(DatasetAccessRules.HasPermission(
            ProjectRole.Collaborator, false, DatasetOperation.PublishVersion));
        Assert.False(DatasetAccessRules.HasPermission(
            ProjectRole.Collaborator, false, DatasetOperation.DeprecateDataset));
        Assert.False(DatasetAccessRules.HasPermission(
            ProjectRole.Collaborator, false, DatasetOperation.ArchiveDataset));
        Assert.False(DatasetAccessRules.HasPermission(
            ProjectRole.Collaborator, false, DatasetOperation.DeleteDataset));
        Assert.False(DatasetAccessRules.HasPermission(
            ProjectRole.Collaborator, false, DatasetOperation.AdminAudit));
    }

    [Fact]
    public void HasPermission_ProjectReviewerCanReadAllContentButHasNoWrites()
    {
        foreach (var operation in AllOperations)
        {
            var expected = ReadOperations.Contains(operation) && operation != DatasetOperation.AdminAudit;

            Assert.Equal(
                expected,
                DatasetAccessRules.HasPermission(ProjectRole.Reviewer, false, operation));
        }

        Assert.False(DatasetAccessRules.HasPermission(
            ProjectRole.Reviewer, false, DatasetOperation.AdminAudit));
    }

    [Fact]
    public void HasPermission_ProjectViewerCanReadOnlyPublishedContentDatasetAndActivity()
    {
        foreach (var operation in AllOperations)
        {
            var expected = ViewerOperations.Contains(operation);

            Assert.Equal(
                expected,
                DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, operation));
        }

        Assert.True(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, DatasetOperation.ViewDataset));
        Assert.True(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, DatasetOperation.ViewActivity));
        Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, DatasetOperation.ViewDraftVersion));
        Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, DatasetOperation.ViewDraftDocuments));
        Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, DatasetOperation.ViewDraftAssets));
        Assert.False(DatasetAccessRules.HasPermission(
            ProjectRole.Viewer, false, DatasetOperation.ViewDraftValidation));
        Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, DatasetOperation.PublishVersion));
        Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, DatasetOperation.DeleteDataset));
    }

    [Fact]
    public void HasPermission_NonMemberAndUnknownRoleAreDeniedEverything()
    {
        foreach (var operation in AllOperations)
        {
            Assert.False(DatasetAccessRules.HasPermission(null, false, operation));
            Assert.False(DatasetAccessRules.HasPermission((ProjectRole)999, false, operation));
        }

        Assert.False(DatasetAccessRules.HasPermission(null, false, (DatasetOperation)999));
    }

    [Fact]
    public void HasPermission_OwnerOnlyOperationsAreNotGrantedToCollaborators()
    {
        foreach (var operation in OwnerOnlyOperations)
        {
            Assert.True(DatasetAccessRules.HasPermission(ProjectRole.Owner, false, operation));
            Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Collaborator, false, operation));
            Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Reviewer, false, operation));
            Assert.False(DatasetAccessRules.HasPermission(ProjectRole.Viewer, false, operation));
        }
    }

    [Fact]
    public void IsWriteOperation_MatchesOnlyMutatingOperations()
    {
        foreach (var operation in AllOperations)
        {
            Assert.Equal(
                AllWriteOperations.Contains(operation),
                DatasetAccessRules.IsWriteOperation(operation));
        }

        Assert.False(DatasetAccessRules.IsWriteOperation(DatasetOperation.AdminAudit));
        Assert.False(DatasetAccessRules.IsWriteOperation((DatasetOperation)999));
    }

    [Theory]
    [InlineData(ProjectStatus.Draft, true)]
    [InlineData(ProjectStatus.Active, true)]
    [InlineData(ProjectStatus.ChangesRequested, true)]
    [InlineData(ProjectStatus.UnderReview, false)]
    [InlineData(ProjectStatus.Approved, false)]
    [InlineData(ProjectStatus.Archived, false)]
    public void CanWriteInProjectStatus_AllowsOnlyEditableProjectStatuses(ProjectStatus status, bool expected)
    {
        Assert.Equal(expected, DatasetAccessRules.CanWriteInProjectStatus(status));
    }

    [Fact]
    public void CanWriteInProjectStatus_RejectsUnknownStatus()
    {
        Assert.False(DatasetAccessRules.CanWriteInProjectStatus((ProjectStatus)999));
    }

    [Fact]
    public void CanReadVersion_EnforcesPublishedOnlyVisibilityForViewer()
    {
        foreach (var status in Enum.GetValues<DatasetVersionStatus>())
        {
            Assert.True(DatasetAccessRules.CanReadVersion(status, null, true));
            Assert.True(DatasetAccessRules.CanReadVersion(status, ProjectRole.Owner, false));
            Assert.True(DatasetAccessRules.CanReadVersion(status, ProjectRole.Collaborator, false));
            Assert.True(DatasetAccessRules.CanReadVersion(status, ProjectRole.Reviewer, false));
            Assert.False(DatasetAccessRules.CanReadVersion(status, null, false));

            Assert.Equal(
                status == DatasetVersionStatus.Published,
                DatasetAccessRules.CanReadVersion(status, ProjectRole.Viewer, false));
        }

        Assert.False(DatasetAccessRules.CanReadVersion(
            (DatasetVersionStatus)999, null, true));
        Assert.False(DatasetAccessRules.CanReadVersion(
            (DatasetVersionStatus)999, ProjectRole.Owner, false));
    }

    [Fact]
    public void AccessRules_HaveNoGlobalReviewerInput()
    {
        var parameters = typeof(DatasetAccessRules)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .SelectMany(method => method.GetParameters())
            .ToArray();

        Assert.DoesNotContain(parameters, parameter =>
            parameter.Name is not null &&
            parameter.Name.Contains("Reviewer", StringComparison.OrdinalIgnoreCase));
    }
}
