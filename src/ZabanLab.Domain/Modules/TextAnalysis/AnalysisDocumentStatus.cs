namespace ZabanLab.Domain.Modules.TextAnalysis;

/// <summary>
/// Outcome of one document inside an analysis run. A document is either completed or failed.
/// </summary>
public enum AnalysisDocumentStatus
{
    Completed = 0,
    Failed = 1
}
