using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Versions;

internal sealed record DatasetValidationIssueDraft(
    ValidationSeverity Severity,
    string Code,
    string Message,
    Guid? DocumentId = null,
    Guid? AssetId = null);

internal sealed record DatasetValidationOutcome(
    int DocumentCount,
    int AssetCount,
    long TotalCharacterCount,
    IReadOnlyList<DatasetValidationIssueDraft> Issues)
{
    public int ErrorCount => Issues.Count(issue => issue.Severity == ValidationSeverity.Error);

    public int WarningCount => Issues.Count(issue => issue.Severity == ValidationSeverity.Warning);
}

/// <summary>
/// Pure corpus and metadata validation rules. It never changes documents, assets or text.
/// </summary>
internal static class DatasetVersionValidationEngine
{
    public static async Task<DatasetValidationOutcome> ValidateAsync(
        Dataset dataset,
        DatasetVersion version,
        IReadOnlyList<DatasetDocument> documents,
        IReadOnlyList<DatasetAsset> assets,
        IFileStorage storage,
        CancellationToken cancellationToken)
    {
        var issues = new List<DatasetValidationIssueDraft>();
        long totalCharacterCount = 0;

        if (documents.Count == 0)
        {
            issues.Add(new DatasetValidationIssueDraft(
                ValidationSeverity.Error,
                DatasetValidationCodes.DocumentsEmpty,
                "The draft version has no documents."));
        }

        foreach (var document in documents)
        {
            totalCharacterCount += document.Text.Length;

            var expectedHash = DatasetDocument.ComputeTextHash(document.Text);
            if (document.CharacterCount != document.Text.Length ||
                !string.Equals(document.TextHash, expectedHash, StringComparison.Ordinal))
            {
                issues.Add(new DatasetValidationIssueDraft(
                    ValidationSeverity.Error,
                    DatasetValidationCodes.DocumentIntegrityMismatch,
                    "The stored character count or text hash does not match the document text.",
                    DocumentId: document.Id));
            }

            if (ContainsDisallowedControlCharacter(document.Text))
            {
                issues.Add(new DatasetValidationIssueDraft(
                    ValidationSeverity.Error,
                    DatasetValidationCodes.DocumentControlCharacter,
                    "The document contains a disallowed control character.",
                    DocumentId: document.Id));
            }

            if (document.Text.Length > DatasetDocument.TextMaxLength)
            {
                issues.Add(new DatasetValidationIssueDraft(
                    ValidationSeverity.Error,
                    DatasetValidationCodes.DocumentTooLong,
                    "The document text exceeds the maximum allowed length.",
                    DocumentId: document.Id));
            }
        }

        var duplicateHashes = documents
            .GroupBy(document => document.TextHash, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        if (duplicateHashes.Count > 0)
        {
            foreach (var document in documents.Where(document =>
                         duplicateHashes.Contains(document.TextHash)))
            {
                issues.Add(new DatasetValidationIssueDraft(
                    ValidationSeverity.Warning,
                    DatasetValidationCodes.DocumentDuplicateText,
                    "Another document in this version has the same text hash.",
                    DocumentId: document.Id));
            }
        }

        if (string.IsNullOrWhiteSpace(version.Source))
        {
            issues.Add(new DatasetValidationIssueDraft(
                ValidationSeverity.Error,
                DatasetValidationCodes.MetadataSourceMissing,
                "The version source is missing."));
        }

        if (string.IsNullOrWhiteSpace(version.License))
        {
            issues.Add(new DatasetValidationIssueDraft(
                ValidationSeverity.Error,
                DatasetValidationCodes.MetadataLicenseMissing,
                "The version license is missing."));
        }

        if (!string.IsNullOrWhiteSpace(version.SourceUrl) && !IsValidHttpUrl(version.SourceUrl))
        {
            issues.Add(new DatasetValidationIssueDraft(
                ValidationSeverity.Error,
                DatasetValidationCodes.MetadataSourceUrlInvalid,
                "The version source URL must be an absolute http or https URL."));
        }

        if (string.IsNullOrWhiteSpace(dataset.LanguageCode))
        {
            issues.Add(new DatasetValidationIssueDraft(
                ValidationSeverity.Error,
                DatasetValidationCodes.MetadataLanguageMissing,
                "The dataset language code is missing."));
        }

        if (string.IsNullOrWhiteSpace(version.Citation))
        {
            issues.Add(new DatasetValidationIssueDraft(
                ValidationSeverity.Warning,
                DatasetValidationCodes.MetadataCitationMissing,
                "The version citation is missing."));
        }

        foreach (var asset in assets)
        {
            var info = await storage.GetInfoAsync(asset.StorageKey, cancellationToken);

            if (info is null)
            {
                issues.Add(new DatasetValidationIssueDraft(
                    ValidationSeverity.Error,
                    DatasetValidationCodes.AssetStorageMissing,
                    "The stored asset file does not exist.",
                    AssetId: asset.Id));
                continue;
            }

            if (info.SizeBytes != asset.SizeBytes)
            {
                issues.Add(new DatasetValidationIssueDraft(
                    ValidationSeverity.Error,
                    DatasetValidationCodes.AssetSizeMismatch,
                    "The stored asset file size does not match the asset metadata.",
                    AssetId: asset.Id));
            }

            if (info.Sha256Hash is not null &&
                !string.Equals(info.Sha256Hash, asset.Sha256Hash, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(new DatasetValidationIssueDraft(
                    ValidationSeverity.Error,
                    DatasetValidationCodes.AssetHashMismatch,
                    "The stored asset file hash does not match the asset metadata.",
                    AssetId: asset.Id));
            }
        }

        return new DatasetValidationOutcome(
            documents.Count,
            assets.Count,
            totalCharacterCount,
            issues);
    }

    public static bool ContainsDisallowedControlCharacter(string text) =>
        text.Any(character =>
            character == '\0' ||
            (character < '\u0020' && character is not ('\t' or '\n' or '\r')));

    private static bool IsValidHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
