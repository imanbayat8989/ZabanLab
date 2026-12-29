namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Audit event type for one dataset action.
/// </summary>
public enum DatasetActivityType
{
    DatasetCreated = 0,
    DatasetUpdated = 1,
    DatasetStatusChanged = 2,
    DatasetDeleted = 3,
    VersionCreated = 4,
    VersionMetadataUpdated = 5,
    VersionPublished = 6,
    VersionDiscarded = 7,
    DocumentsAdded = 8,
    DocumentUpdated = 9,
    DocumentRemoved = 10,
    AssetUploaded = 11,
    AssetRemoved = 12,
    ValidationPassed = 13,
    ValidationFailed = 14
}
