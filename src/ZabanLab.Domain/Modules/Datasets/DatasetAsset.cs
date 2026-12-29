using System.Text.RegularExpressions;
using ZabanLab.Domain.Common;

namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Metadata for one original uploaded source file. File bytes live outside PostgreSQL.
/// </summary>
public sealed class DatasetAsset : AuditableEntity
{
    public const int FileNameMaxLength = 255;
    public const int ContentTypeMaxLength = 100;
    public const int StorageProviderMaxLength = 32;
    public const int StorageKeyMaxLength = 500;
    public const int Sha256HashLength = 64;

    private static readonly Regex StorageKeyPattern = new(
        "^assets/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\\.[a-z0-9]{1,10}$",
        RegexOptions.CultureInvariant);

    private DatasetAsset()
    {
    }

    private DatasetAsset(
        Guid datasetVersionId,
        DatasetAssetType assetType,
        string fileName,
        string contentType,
        long sizeBytes,
        string sha256Hash,
        string storageProvider,
        string storageKey)
    {
        DatasetVersionId = datasetVersionId;
        AssetType = assetType;
        FileName = fileName;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        Sha256Hash = sha256Hash;
        StorageProvider = storageProvider;
        StorageKey = storageKey;
    }

    public Guid DatasetVersionId { get; private set; }

    public DatasetAssetType AssetType { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public string Sha256Hash { get; private set; } = string.Empty;

    public string StorageProvider { get; private set; } = string.Empty;

    /// <summary>
    /// Internal provider key. It never appears in API DTOs, errors or logs.
    /// </summary>
    public string StorageKey { get; private set; } = string.Empty;

    public static DatasetAsset Create(
        Guid datasetVersionId,
        DatasetAssetType assetType,
        string fileName,
        string contentType,
        long sizeBytes,
        string sha256Hash,
        string storageProvider,
        string storageKey)
    {
        if (datasetVersionId == Guid.Empty)
        {
            throw new DomainValidationException("An asset must belong to a dataset version.");
        }

        if (!Enum.IsDefined(assetType))
        {
            throw new DomainValidationException("Unknown dataset asset type.");
        }

        return new DatasetAsset(
            datasetVersionId,
            assetType,
            NormalizeFileName(fileName),
            NormalizeRequired(contentType, ContentTypeMaxLength, "asset content type"),
            ValidateSize(sizeBytes),
            ValidateSha256Hash(sha256Hash),
            NormalizeRequired(storageProvider, StorageProviderMaxLength, "storage provider"),
            ValidateStorageKey(storageKey));
    }

    private static long ValidateSize(long sizeBytes)
    {
        if (sizeBytes <= 0)
        {
            throw new DomainValidationException("An asset size must be greater than zero.");
        }

        return sizeBytes;
    }

    private static string ValidateSha256Hash(string sha256Hash)
    {
        if (string.IsNullOrEmpty(sha256Hash) ||
            sha256Hash.Length != Sha256HashLength ||
            sha256Hash.Any(character => !char.IsAsciiHexDigitLower(character)))
        {
            throw new DomainValidationException(
                "An asset SHA-256 hash must be 64 lower-case hexadecimal characters.");
        }

        return sha256Hash;
    }

    private static string NormalizeFileName(string fileName)
    {
        var trimmed = fileName?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException("An asset file name is required.");
        }

        if (trimmed.Length > FileNameMaxLength)
        {
            throw new DomainValidationException(
                $"An asset file name cannot be longer than {FileNameMaxLength} characters.");
        }

        if (trimmed is "." or ".." ||
            trimmed.IndexOfAny(['/', '\\']) >= 0 ||
            trimmed.Any(char.IsControl))
        {
            throw new DomainValidationException(
                "An asset file name must be a safe display name without path segments or control characters.");
        }

        return trimmed;
    }

    private static string NormalizeRequired(string? value, int maxLength, string fieldName)
    {
        var trimmed = value?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainValidationException($"A {fieldName} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException(
                $"A {fieldName} cannot be longer than {maxLength} characters.");
        }

        if (trimmed.Any(char.IsControl))
        {
            throw new DomainValidationException($"A {fieldName} cannot contain control characters.");
        }

        return trimmed;
    }

    private static string ValidateStorageKey(string storageKey)
    {
        if (string.IsNullOrEmpty(storageKey) ||
            storageKey.Length > StorageKeyMaxLength ||
            !StorageKeyPattern.IsMatch(storageKey))
        {
            throw new DomainValidationException(
                "An asset storage key must use the provider key format assets/{yyyy}/{MM}/{guid:N}{ext}.");
        }

        return storageKey;
    }
}
