using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Application.Modules.TextAnalysis.Contracts;

/// <summary>
/// Aggregate output stored on a completed analysis run. Unique-word totals are intentionally
/// omitted because summing per-document unique counts is not an exact corpus-wide count.
/// </summary>
public sealed record AnalysisOutputSummary(
    string SchemaVersion,
    int InputCount,
    int CompletedDocumentCount,
    int FailedDocumentCount,
    long TotalRawCharacters,
    long TotalRawCharactersWithoutWhitespace,
    long TotalRawUtf8Bytes,
    long TotalNormalizedCharacters,
    long TotalNormalizedCharactersWithoutWhitespace,
    long TotalNormalizedUtf8Bytes,
    long TotalLines,
    long TotalSentences,
    long TotalTokens,
    long TotalWordTokens,
    long TotalPunctuationTokens,
    long TotalNumberTokens,
    long TotalUrlTokens,
    long TotalEmailTokens,
    long TotalMentionTokens,
    long TotalHashtagTokens,
    long TotalEmojiTokens,
    long TotalSymbolTokens,
    long TotalZwnj,
    long TotalDigits,
    string PipelineVersion,
    string ServiceVersion,
    string PythonConfigurationHash,
    string TokenizerImplementation,
    string TokenizerVersion,
    string TokenizerAdapterVersion);

/// <summary>
/// Schema version of the persisted output summary.
/// </summary>
public static class AnalysisSummarySchema
{
    public const string Version = "1.0.0";

    public const string SupportedAnalysisType = nameof(AnalysisType.TextPreprocessing);
}

public sealed record AnalysisRunSummaryDto(
    Guid Id,
    Guid ProjectId,
    Guid DatasetId,
    Guid DatasetVersionId,
    int DatasetVersionNumber,
    int ContentRevision,
    string AnalysisType,
    string? PipelineVersion,
    string? ServiceVersion,
    string ConfigurationHash,
    string Status,
    int InputCount,
    int ProcessedCount,
    int FailedCount,
    string? ErrorCode,
    string? ErrorMessage,
    Guid? RequestedByUserId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset? FailedAtUtc);

public sealed record AnalysisRunDto(
    Guid Id,
    Guid ProjectId,
    Guid DatasetId,
    Guid DatasetVersionId,
    int DatasetVersionNumber,
    int ContentRevision,
    string AnalysisType,
    string? PipelineVersion,
    string? ServiceVersion,
    string ConfigurationHash,
    string Status,
    int InputCount,
    int ProcessedCount,
    int FailedCount,
    string? SummarySchemaVersion,
    AnalysisOutputSummary? OutputSummary,
    string? ErrorCode,
    string? ErrorMessage,
    Guid? RequestedByUserId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset? FailedAtUtc);

public sealed record AnalysisDocumentResultDto(
    Guid DocumentId,
    string? ExternalId,
    string TextHash,
    int DocumentOrder,
    string Status,
    int RawCharacterCount,
    int RawCharacterCountWithoutWhitespace,
    int RawUtf8ByteCount,
    int NormalizedCharacterCount,
    int NormalizedCharacterCountWithoutWhitespace,
    int NormalizedUtf8ByteCount,
    int LineCount,
    int SentenceCount,
    int TokenCount,
    int WordTokenCount,
    int UniqueTokenCount,
    int UniqueWordCount,
    double? AverageWordLength,
    int PunctuationTokenCount,
    int NumberTokenCount,
    int UrlTokenCount,
    int EmailTokenCount,
    int MentionTokenCount,
    int HashtagTokenCount,
    int EmojiTokenCount,
    int SymbolTokenCount,
    int ZwnjCount,
    int DigitCount,
    string? ErrorCode,
    string? ErrorMessage);
