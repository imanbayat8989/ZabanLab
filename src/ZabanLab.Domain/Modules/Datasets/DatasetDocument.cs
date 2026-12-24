using System.Security.Cryptography;
using System.Text;
using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// One text record inside a dataset version. Text is stored exactly as supplied,
/// without Unicode normalization or trimming.
/// </summary>
public sealed class DatasetDocument : AuditableEntity
{
    public const int TextMaxLength = 100000;
    public const int ExternalIdMaxLength = 100;
    public const int TitleMaxLength = 300;
    public const int TextHashLength = 64;

    private DatasetDocument()
    {
    }

    private DatasetDocument(Guid datasetVersionId, string text, string? externalId, string? title)
    {
        DatasetVersionId = datasetVersionId;
        Text = text;
        ExternalId = externalId;
        Title = title;
        CharacterCount = text.Length;
        TextHash = ComputeTextHash(text);
    }

    public Guid DatasetVersionId { get; private set; }

    public string? ExternalId { get; private set; }

    public string? Title { get; private set; }

    public string Text { get; private set; } = string.Empty;

    public int CharacterCount { get; private set; }

    public string TextHash { get; private set; } = string.Empty;

    public static DatasetDocument Create(
        Guid datasetVersionId,
        string text,
        string? externalId = null,
        string? title = null)
    {
        if (datasetVersionId == Guid.Empty)
        {
            throw new DomainValidationException("A document must belong to a dataset version.");
        }

        return new DatasetDocument(
            datasetVersionId,
            ValidateText(text),
            NormalizeOptional(externalId, ExternalIdMaxLength, "external id"),
            NormalizeOptional(title, TitleMaxLength, "title"));
    }

    /// <summary>
    /// Replaces the editable document fields and recalculates count and hash.
    /// The handler guards the Draft version and increments ContentRevision once per PUT.
    /// </summary>
    public bool Update(string? externalId, string? title, string text)
    {
        var validatedText = ValidateText(text);
        var normalizedExternalId = NormalizeOptional(externalId, ExternalIdMaxLength, "external id");
        var normalizedTitle = NormalizeOptional(title, TitleMaxLength, "title");

        var changed =
            !string.Equals(Text, validatedText, StringComparison.Ordinal) ||
            !string.Equals(ExternalId, normalizedExternalId, StringComparison.Ordinal) ||
            !string.Equals(Title, normalizedTitle, StringComparison.Ordinal);

        Text = validatedText;
        ExternalId = normalizedExternalId;
        Title = normalizedTitle;
        CharacterCount = validatedText.Length;
        TextHash = ComputeTextHash(validatedText);

        return changed;
    }

    /// <summary>
    /// Lower-case SHA-256 hex over the UTF-8 bytes of the exact text.
    /// </summary>
    public static string ComputeTextHash(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));

        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string ValidateText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new DomainValidationException("Document text is required.");
        }

        if (text.Length > TextMaxLength)
        {
            throw new DomainValidationException(
                $"Document text cannot be longer than {TextMaxLength} characters.");
        }

        return text;
    }

    private static string? NormalizeOptional(string? value, int maxLength, string fieldName)
    {
        var trimmed = value?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException(
                $"A document {fieldName} cannot be longer than {maxLength} characters.");
        }

        return trimmed;
    }
}
