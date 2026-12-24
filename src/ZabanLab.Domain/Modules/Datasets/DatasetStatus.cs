namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Lifecycle state of one research dataset. Soft deletion is tracked separately.
/// </summary>
public enum DatasetStatus
{
    Draft = 0,
    Active = 1,
    Deprecated = 2,
    Archived = 3
}
