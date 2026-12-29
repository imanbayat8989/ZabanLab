using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.TextAnalysis;

/// <summary>
/// Persisted summary for one document inside an analysis run. Identifier columns are
/// snapshots of the published document, not foreign keys, so results stay valid if a
/// document row is later purged. Full normalized text and token arrays are not stored.
/// </summary>
public sealed class AnalysisDocumentResult : Entity
{
    public const int ExternalIdMaxLength = 100;
    public const int TextHashLength = 64;
    public const int ErrorCodeMaxLength = 64;
    public const int ErrorMessageMaxLength = 500;

    private AnalysisDocumentResult()
    {
    }

    private AnalysisDocumentResult(
        Guid analysisRunId,
        Guid datasetDocumentId,
        string? externalId,
        string textHash,
        int documentOrder,
        AnalysisDocumentStatus status,
        AnalysisDocumentMetrics metrics,
        string? errorCode,
        string? errorMessage)
    {
        AnalysisRunId = analysisRunId;
        DatasetDocumentId = datasetDocumentId;
        ExternalId = externalId;
        TextHash = textHash;
        DocumentOrder = documentOrder;
        Status = status;
        SetMetrics(metrics);
        ErrorCode = errorCode;
        ErrorMessage = errorMessage;
    }

    public Guid AnalysisRunId { get; private set; }

    public Guid DatasetDocumentId { get; private set; }

    public string? ExternalId { get; private set; }

    public string TextHash { get; private set; } = string.Empty;

    public int DocumentOrder { get; private set; }

    public AnalysisDocumentStatus Status { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorMessage { get; private set; }

    public int RawCharacterCount { get; private set; }

    public int RawCharacterCountWithoutWhitespace { get; private set; }

    public int RawUtf8ByteCount { get; private set; }

    public int NormalizedCharacterCount { get; private set; }

    public int NormalizedCharacterCountWithoutWhitespace { get; private set; }

    public int NormalizedUtf8ByteCount { get; private set; }

    public int LineCount { get; private set; }

    public int SentenceCount { get; private set; }

    public int TokenCount { get; private set; }

    public int WordTokenCount { get; private set; }

    public int UniqueTokenCount { get; private set; }

    public int UniqueWordCount { get; private set; }

    public double? AverageWordLength { get; private set; }

    public int PunctuationTokenCount { get; private set; }

    public int NumberTokenCount { get; private set; }

    public int UrlTokenCount { get; private set; }

    public int EmailTokenCount { get; private set; }

    public int MentionTokenCount { get; private set; }

    public int HashtagTokenCount { get; private set; }

    public int EmojiTokenCount { get; private set; }

    public int SymbolTokenCount { get; private set; }

    public int ZwnjCount { get; private set; }

    public int DigitCount { get; private set; }

    public static AnalysisDocumentResult CreateCompleted(
        Guid analysisRunId,
        Guid datasetDocumentId,
        string? externalId,
        string textHash,
        int documentOrder,
        AnalysisDocumentMetrics metrics)
    {
        ValidateIdentity(analysisRunId, datasetDocumentId, textHash, documentOrder);
        ValidateMetrics(metrics);

        return new AnalysisDocumentResult(
            analysisRunId,
            datasetDocumentId,
            NormalizeExternalId(externalId),
            textHash,
            documentOrder,
            AnalysisDocumentStatus.Completed,
            metrics,
            null,
            null);
    }

    public static AnalysisDocumentResult CreateFailed(
        Guid analysisRunId,
        Guid datasetDocumentId,
        string? externalId,
        string textHash,
        int documentOrder,
        string errorCode,
        string errorMessage)
    {
        ValidateIdentity(analysisRunId, datasetDocumentId, textHash, documentOrder);
        var normalizedCode = NormalizeRequired(errorCode, ErrorCodeMaxLength, "error code");
        var normalizedMessage = NormalizeRequired(errorMessage, ErrorMessageMaxLength, "error message");

        return new AnalysisDocumentResult(
            analysisRunId,
            datasetDocumentId,
            NormalizeExternalId(externalId),
            textHash,
            documentOrder,
            AnalysisDocumentStatus.Failed,
            AnalysisDocumentMetrics.Empty,
            normalizedCode,
            normalizedMessage);
    }

    /// <summary>
    /// Replaces the outcome of a document when a reclaimed worker runs the same document again.
    /// Snapshot fields (run, document, hash, order) never change.
    /// </summary>
    public void ApplyCompleted(AnalysisDocumentMetrics metrics)
    {
        ValidateMetrics(metrics);

        Status = AnalysisDocumentStatus.Completed;
        SetMetrics(metrics);
        ErrorCode = null;
        ErrorMessage = null;
    }

    public void ApplyFailed(string errorCode, string errorMessage)
    {
        Status = AnalysisDocumentStatus.Failed;
        SetMetrics(AnalysisDocumentMetrics.Empty);
        ErrorCode = NormalizeRequired(errorCode, ErrorCodeMaxLength, "error code");
        ErrorMessage = NormalizeRequired(errorMessage, ErrorMessageMaxLength, "error message");
    }

    /// <summary>
    /// Copies the outcome of a newly processed result for the same run and document snapshot.
    /// </summary>
    public void ApplyFrom(AnalysisDocumentResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!string.Equals(TextHash, result.TextHash, StringComparison.Ordinal))
        {
            throw new DomainException("A document result snapshot hash cannot change.");
        }

        if (result.Status == AnalysisDocumentStatus.Completed)
        {
            ApplyCompleted(result.ToMetrics());
        }
        else
        {
            ApplyFailed(result.ErrorCode!, result.ErrorMessage!);
        }
    }

    private AnalysisDocumentMetrics ToMetrics() =>
        new(
            RawCharacterCount,
            RawCharacterCountWithoutWhitespace,
            RawUtf8ByteCount,
            NormalizedCharacterCount,
            NormalizedCharacterCountWithoutWhitespace,
            NormalizedUtf8ByteCount,
            LineCount,
            SentenceCount,
            TokenCount,
            WordTokenCount,
            UniqueTokenCount,
            UniqueWordCount,
            AverageWordLength,
            PunctuationTokenCount,
            NumberTokenCount,
            UrlTokenCount,
            EmailTokenCount,
            MentionTokenCount,
            HashtagTokenCount,
            EmojiTokenCount,
            SymbolTokenCount,
            ZwnjCount,
            DigitCount);

    private void SetMetrics(AnalysisDocumentMetrics metrics)
    {
        RawCharacterCount = metrics.RawCharacterCount;
        RawCharacterCountWithoutWhitespace = metrics.RawCharacterCountWithoutWhitespace;
        RawUtf8ByteCount = metrics.RawUtf8ByteCount;
        NormalizedCharacterCount = metrics.NormalizedCharacterCount;
        NormalizedCharacterCountWithoutWhitespace = metrics.NormalizedCharacterCountWithoutWhitespace;
        NormalizedUtf8ByteCount = metrics.NormalizedUtf8ByteCount;
        LineCount = metrics.LineCount;
        SentenceCount = metrics.SentenceCount;
        TokenCount = metrics.TokenCount;
        WordTokenCount = metrics.WordTokenCount;
        UniqueTokenCount = metrics.UniqueTokenCount;
        UniqueWordCount = metrics.UniqueWordCount;
        AverageWordLength = metrics.AverageWordLength;
        PunctuationTokenCount = metrics.PunctuationTokenCount;
        NumberTokenCount = metrics.NumberTokenCount;
        UrlTokenCount = metrics.UrlTokenCount;
        EmailTokenCount = metrics.EmailTokenCount;
        MentionTokenCount = metrics.MentionTokenCount;
        HashtagTokenCount = metrics.HashtagTokenCount;
        EmojiTokenCount = metrics.EmojiTokenCount;
        SymbolTokenCount = metrics.SymbolTokenCount;
        ZwnjCount = metrics.ZwnjCount;
        DigitCount = metrics.DigitCount;
    }

    private static void ValidateIdentity(
        Guid analysisRunId,
        Guid datasetDocumentId,
        string textHash,
        int documentOrder)
    {
        if (analysisRunId == Guid.Empty)
        {
            throw new DomainValidationException("A document result must belong to an analysis run.");
        }

        if (datasetDocumentId == Guid.Empty)
        {
            throw new DomainValidationException("A document result must reference a document.");
        }

        if (string.IsNullOrWhiteSpace(textHash) || textHash.Length != TextHashLength)
        {
            throw new DomainValidationException(
                $"A document result text hash must have {TextHashLength} characters.");
        }

        if (documentOrder < 1)
        {
            throw new DomainValidationException("A document order must be at least 1.");
        }
    }

    private static void ValidateMetrics(AnalysisDocumentMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        if (metrics.RawCharacterCount < 0 ||
            metrics.RawCharacterCountWithoutWhitespace < 0 ||
            metrics.RawUtf8ByteCount < 0 ||
            metrics.NormalizedCharacterCount < 0 ||
            metrics.NormalizedCharacterCountWithoutWhitespace < 0 ||
            metrics.NormalizedUtf8ByteCount < 0 ||
            metrics.LineCount < 0 ||
            metrics.SentenceCount < 0 ||
            metrics.TokenCount < 0 ||
            metrics.WordTokenCount < 0 ||
            metrics.UniqueTokenCount < 0 ||
            metrics.UniqueWordCount < 0 ||
            metrics.PunctuationTokenCount < 0 ||
            metrics.NumberTokenCount < 0 ||
            metrics.UrlTokenCount < 0 ||
            metrics.EmailTokenCount < 0 ||
            metrics.MentionTokenCount < 0 ||
            metrics.HashtagTokenCount < 0 ||
            metrics.EmojiTokenCount < 0 ||
            metrics.SymbolTokenCount < 0 ||
            metrics.ZwnjCount < 0 ||
            metrics.DigitCount < 0)
        {
            throw new DomainValidationException("Document metrics cannot be negative.");
        }

        if (metrics.AverageWordLength is < 0 or double.NaN or double.PositiveInfinity or double.NegativeInfinity)
        {
            throw new DomainValidationException("The average word length is not a finite non-negative number.");
        }

        if (metrics.RawCharacterCountWithoutWhitespace > metrics.RawCharacterCount ||
            metrics.NormalizedCharacterCountWithoutWhitespace > metrics.NormalizedCharacterCount)
        {
            throw new DomainValidationException(
                "Character counts without whitespace cannot exceed full character counts.");
        }

        if (metrics.RawUtf8ByteCount < metrics.RawCharacterCount ||
            metrics.NormalizedUtf8ByteCount < metrics.NormalizedCharacterCount)
        {
            throw new DomainValidationException(
                "UTF-8 byte counts cannot be smaller than character counts.");
        }

        if (metrics.WordTokenCount > metrics.TokenCount ||
            metrics.UniqueTokenCount > metrics.TokenCount ||
            metrics.UniqueWordCount > metrics.WordTokenCount)
        {
            throw new DomainValidationException("Document token counts are inconsistent.");
        }

        if (metrics.PunctuationTokenCount > metrics.TokenCount ||
            metrics.NumberTokenCount > metrics.TokenCount ||
            metrics.UrlTokenCount > metrics.TokenCount ||
            metrics.EmailTokenCount > metrics.TokenCount ||
            metrics.MentionTokenCount > metrics.TokenCount ||
            metrics.HashtagTokenCount > metrics.TokenCount ||
            metrics.EmojiTokenCount > metrics.TokenCount ||
            metrics.SymbolTokenCount > metrics.TokenCount)
        {
            throw new DomainValidationException("Document token type counts are inconsistent.");
        }

        var typedTokenCount =
            (long)metrics.WordTokenCount +
            metrics.PunctuationTokenCount +
            metrics.NumberTokenCount +
            metrics.UrlTokenCount +
            metrics.EmailTokenCount +
            metrics.MentionTokenCount +
            metrics.HashtagTokenCount +
            metrics.EmojiTokenCount +
            metrics.SymbolTokenCount;

        if (typedTokenCount != metrics.TokenCount)
        {
            throw new DomainValidationException(
                "Document token counts must equal the sum of all token types.");
        }

        if (metrics.DigitCount > metrics.NormalizedCharacterCount ||
            metrics.ZwnjCount > metrics.NormalizedCharacterCount)
        {
            throw new DomainValidationException(
                "Document character occurrence counts cannot exceed the normalized character count.");
        }
    }

    private static string? NormalizeExternalId(string? value)
    {
        var trimmed = value?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > ExternalIdMaxLength)
        {
            throw new DomainValidationException(
                $"A document external id cannot be longer than {ExternalIdMaxLength} characters.");
        }

        return trimmed;
    }

    private static string NormalizeRequired(string? value, int maxLength, string fieldName)
    {
        var trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException($"A document result {fieldName} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException(
                $"A document result {fieldName} cannot be longer than {maxLength} characters.");
        }

        return trimmed;
    }
}
