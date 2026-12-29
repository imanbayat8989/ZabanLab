namespace ZabanLab.Domain.Modules.TextAnalysis;

/// <summary>
/// Deterministic statistics returned by the Python NLP pipeline for one document.
/// No metric is invented on the .NET side; every value comes from the service response.
/// </summary>
public sealed record AnalysisDocumentMetrics(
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
    int DigitCount)
{
    public static AnalysisDocumentMetrics Empty { get; } = new(
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
