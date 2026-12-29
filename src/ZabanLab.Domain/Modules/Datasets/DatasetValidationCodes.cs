namespace ZabanLab.Domain.Modules.Datasets;

/// <summary>
/// Stable validation issue codes.
/// </summary>
public static class DatasetValidationCodes
{
    public const string DocumentsEmpty = "documents.empty";
    public const string DocumentIntegrityMismatch = "document.integrity_mismatch";
    public const string DocumentControlCharacter = "document.control_character";
    public const string DocumentTooLong = "document.too_long";
    public const string DocumentDuplicateText = "document.duplicate_text";
    public const string MetadataSourceMissing = "metadata.source_missing";
    public const string MetadataLicenseMissing = "metadata.license_missing";
    public const string MetadataSourceUrlInvalid = "metadata.source_url_invalid";
    public const string MetadataLanguageMissing = "metadata.language_missing";
    public const string MetadataCitationMissing = "metadata.citation_missing";
    public const string AssetStorageMissing = "asset.storage_missing";
    public const string AssetSizeMismatch = "asset.size_mismatch";
    public const string AssetHashMismatch = "asset.hash_mismatch";
}
