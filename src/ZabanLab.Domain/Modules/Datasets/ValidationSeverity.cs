namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Severity of one validation issue. Errors block publishing; warnings inform.
/// </summary>
public enum ValidationSeverity
{
    Error = 0,
    Warning = 1
}
