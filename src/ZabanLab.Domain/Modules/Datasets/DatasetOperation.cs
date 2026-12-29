namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Operations checked by dataset access rules.
/// </summary>
public enum DatasetOperation
{
    ViewDataset = 0,
    ViewActivity = 1,
    ViewDraftVersion = 2,
    ViewPublishedVersion = 3,
    ViewDraftValidation = 4,
    ViewPublishedValidation = 5,
    ViewDraftDocuments = 6,
    ViewPublishedDocuments = 7,
    ViewDraftAssets = 8,
    ViewPublishedAssets = 9,
    AdminAudit = 10,
    CreateDataset = 11,
    UpdateDatasetMetadata = 12,
    CreateVersion = 13,
    UpdateDraftVersionMetadata = 14,
    AddDocument = 15,
    UpdateDocument = 16,
    RemoveDocument = 17,
    UploadAsset = 18,
    RemoveAsset = 19,
    RunValidation = 20,
    DiscardVersion = 21,
    PublishVersion = 22,
    DeprecateDataset = 23,
    ArchiveDataset = 24,
    DeleteDataset = 25,
    CreateAnalysis = 26,
    ViewAnalysis = 27
}
