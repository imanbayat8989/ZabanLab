namespace ZabanLab.Application.Common.Models.Ai;

/// <summary>
/// Text sent to the AI service. Persian text is passed as UTF-8 JSON.
/// </summary>
public sealed record AiAnalysisRequest(
    string Text,
    string AnalysisType,
    Guid ProjectId,
    Guid RequestedByUserId);

/// <summary>
/// Prediction returned by the AI service.
/// </summary>
public sealed record AiAnalysisResult(
    string Label,
    decimal Confidence,
    string ModelName,
    string? ModelVersion = null,
    IReadOnlyDictionary<string, decimal>? Scores = null);

/// <summary>
/// Result of a health probe against the AI service.
/// </summary>
public sealed record AiServiceHealth(
    bool IsAvailable,
    string? Version = null,
    TimeSpan? Latency = null);
