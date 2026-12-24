namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// State of one dataset version. Published and Discarded versions are immutable.
/// </summary>
public enum DatasetVersionStatus
{
    Draft = 0,
    Published = 1,
    Discarded = 2
}
