namespace ZabanLab.Application.Common.Models.Ai;

/// <summary>
/// Normalization options sent to the Python AI service. The property names and values
/// match the Python request contract exactly.
/// </summary>
public sealed record PersianNlpOptions
{
    public string WhitespaceMode { get; init; } = "collapse";

    public string DigitPolicy { get; init; } = "preserve";

    public bool RemoveDiacritics { get; init; }

    public bool RemoveTatweel { get; init; }

    public bool RemovePunctuation { get; init; }

    public bool RemoveStopWords { get; init; }

    public bool LowercaseEnglish { get; init; }
}

/// <summary>
/// Request body for the normalize, tokenize and process operations.
/// </summary>
public sealed record PersianTextRequest(
    string Text,
    PersianNlpOptions? Options = null);

/// <summary>
/// Request body for the statistics operation.
/// </summary>
public sealed record PersianStatisticsRequest(
    string Text,
    PersianNlpOptions? Options = null,
    bool IncludeTopWords = false,
    int TopWordsLimit = 20);

/// <summary>
/// Health result returned by the Python AI service probe.
/// </summary>
public sealed record PersianAiHealth(
    bool IsAvailable,
    string? ServiceVersion = null,
    string? PipelineVersion = null,
    TimeSpan? Latency = null);

/// <summary>
/// A token returned by the Python tokenizer.
/// </summary>
public sealed record PersianNlpToken(
    int Index,
    string Text,
    string Type,
    int Start,
    int End);

/// <summary>
/// One entry in the top-words statistics.
/// </summary>
public sealed record PersianTopWord(
    string Text,
    int Count);

/// <summary>
/// Statistics returned by the Python service.
/// </summary>
public sealed record PersianTextStatistics(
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
    IReadOnlyList<PersianTopWord> TopWords);

/// <summary>
/// Tokenizer metadata returned by the Python service.
/// </summary>
public sealed record PersianTokenizerMetadata(
    string Implementation,
    string Version,
    string AdapterVersion);

/// <summary>
/// Applied configuration returned by the Python service.
/// </summary>
public sealed record PersianAppliedConfiguration(
    PersianNlpOptions Normalization,
    PersianTokenizerMetadata Tokenizer);

/// <summary>
/// Result of the normalize operation.
/// </summary>
public sealed record PersianNormalizeResult(
    string OriginalText,
    string NormalizedText,
    string PipelineVersion,
    string ServiceVersion,
    string ConfigurationHash,
    IReadOnlyList<string> AppliedSteps,
    PersianAppliedConfiguration AppliedConfiguration);

/// <summary>
/// Result of the tokenize operation.
/// </summary>
public sealed record PersianTokenizeResult(
    string OriginalText,
    string NormalizedText,
    string PipelineVersion,
    string ServiceVersion,
    string ConfigurationHash,
    IReadOnlyList<string> AppliedSteps,
    PersianAppliedConfiguration AppliedConfiguration,
    IReadOnlyList<PersianNlpToken> Tokens);

/// <summary>
/// Result of the statistics operation.
/// </summary>
public sealed record PersianStatisticsResult(
    string OriginalText,
    string NormalizedText,
    string PipelineVersion,
    string ServiceVersion,
    string ConfigurationHash,
    IReadOnlyList<string> AppliedSteps,
    PersianAppliedConfiguration AppliedConfiguration,
    PersianTextStatistics Statistics);

/// <summary>
/// Result of the process operation.
/// </summary>
public sealed record PersianProcessResult(
    string OriginalText,
    string NormalizedText,
    string PipelineVersion,
    string ServiceVersion,
    string ConfigurationHash,
    IReadOnlyList<string> AppliedSteps,
    PersianAppliedConfiguration AppliedConfiguration,
    IReadOnlyList<PersianNlpToken> Tokens,
    PersianTextStatistics Statistics);

/// <summary>
/// Limits shared by the .NET API and the Python service.
/// </summary>
public static class PersianNlpLimits
{
    public const int MaxTextLength = 100_000;

    public const int MinTopWordsLimit = 1;

    public const int DefaultTopWordsLimit = 20;

    public const int MaxTopWordsLimit = 100;
}
