namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Result of one validation run. A run with any error is Failed.
/// </summary>
public enum ValidationRunStatus
{
    Passed = 0,
    Failed = 1
}
