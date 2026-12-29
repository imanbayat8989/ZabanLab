namespace ZabanLab.Application.Modules.Datasets.Contracts;

public sealed record DatasetDto(
    Guid Id,
    Guid ProjectId,
    string Name,
    string? Description,
    string LanguageCode,
    string Status,
    int LatestVersionNumber,
    int? DraftVersionNumber,
    int? LatestPublishedVersionNumber,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc);

public sealed record DatasetVersionDto(
    Guid Id,
    Guid DatasetId,
    int VersionNumber,
    string Status,
    string? Description,
    string? Source,
    string? License,
    string? SourceUrl,
    string? Citation,
    int ContentRevision,
    int DocumentCount,
    int AssetCount,
    long TotalCharacterCount,
    DateTimeOffset? PublishedAtUtc,
    Guid? PublishedByUserId,
    DateTimeOffset? DiscardedAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc);

public sealed record DatasetDocumentSummaryDto(
    Guid Id,
    Guid DatasetVersionId,
    string? ExternalId,
    string? Title,
    int CharacterCount,
    string TextHash,
    DateTimeOffset CreatedAtUtc);

public sealed record DatasetDocumentDto(
    Guid Id,
    Guid DatasetVersionId,
    string? ExternalId,
    string? Title,
    int CharacterCount,
    string TextHash,
    string Text,
    DateTimeOffset CreatedAtUtc);

public sealed record DatasetDocumentBatchResultDto(
    int AddedCount,
    IReadOnlyList<Guid> DocumentIds);

public sealed record DatasetAssetDto(
    Guid Id,
    Guid DatasetVersionId,
    string AssetType,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256Hash,
    string StorageProvider,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Application result for an authorized asset download. The API streams Content and
/// disposes it after the response completes.
/// </summary>
public sealed record DatasetAssetDownload(
    Guid AssetId,
    string FileName,
    string ContentType,
    long SizeBytes,
    Stream Content);

public sealed record DatasetValidationRunSummaryDto(
    Guid Id,
    Guid DatasetVersionId,
    int RunNumber,
    string Status,
    int ContentRevision,
    int ErrorCount,
    int WarningCount,
    bool IsTruncated,
    DateTimeOffset RunAtUtc,
    Guid RunByUserId);

public sealed record DatasetValidationIssueDto(
    string Severity,
    string Code,
    string Message,
    Guid? DocumentId,
    Guid? AssetId);

public sealed record DatasetValidationRunDto(
    Guid Id,
    Guid DatasetVersionId,
    int RunNumber,
    string Status,
    int ContentRevision,
    int DocumentCount,
    int AssetCount,
    long TotalCharacterCount,
    int ErrorCount,
    int WarningCount,
    bool IsTruncated,
    DateTimeOffset RunAtUtc,
    Guid RunByUserId,
    IReadOnlyList<DatasetValidationIssueDto> Issues);

public sealed record DatasetActivityDto(
    Guid Id,
    Guid DatasetId,
    Guid? ActorUserId,
    string Type,
    string Summary,
    DateTimeOffset CreatedAtUtc);

public sealed record DeletedDatasetDto(
    Guid Id,
    Guid ProjectId,
    string Name,
    string Status,
    int LatestVersionNumber,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DeletedAtUtc,
    Guid? DeletedByUserId);
