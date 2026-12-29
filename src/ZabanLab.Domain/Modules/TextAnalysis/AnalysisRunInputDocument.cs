using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.TextAnalysis;

/// <summary>
/// One ordered document in the immutable input snapshot of an analysis run.
/// The snapshot binds a run to exact document identities, order and text hashes at creation.
/// </summary>
public sealed class AnalysisRunInputDocument
{
    public const int TextHashLength = 64;

    private AnalysisRunInputDocument()
    {
    }

    public AnalysisRunInputDocument(
        Guid analysisRunId,
        Guid datasetDocumentId,
        string textHash,
        int documentOrder)
    {
        if (analysisRunId == Guid.Empty)
        {
            throw new DomainValidationException("An input snapshot row must belong to an analysis run.");
        }

        if (datasetDocumentId == Guid.Empty)
        {
            throw new DomainValidationException("An input snapshot row must reference a document.");
        }

        var normalizedHash = textHash?.Trim() ?? string.Empty;

        if (normalizedHash.Length != TextHashLength ||
            !normalizedHash.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new DomainValidationException(
                $"An input snapshot text hash must be {TextHashLength} lower-case hexadecimal characters.");
        }

        if (documentOrder < 1)
        {
            throw new DomainValidationException("An input snapshot document order must be at least 1.");
        }

        AnalysisRunId = analysisRunId;
        DatasetDocumentId = datasetDocumentId;
        TextHash = normalizedHash;
        DocumentOrder = documentOrder;
    }

    public Guid AnalysisRunId { get; private set; }

    public Guid DatasetDocumentId { get; private set; }

    public string TextHash { get; private set; } = string.Empty;

    public int DocumentOrder { get; private set; }
}
