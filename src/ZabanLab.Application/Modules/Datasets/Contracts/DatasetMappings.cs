using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Contracts;

internal static class DatasetMappings
{
    public static DatasetDto ToDto(
        this Dataset dataset,
        int? draftVersionNumber,
        int? latestPublishedVersionNumber) =>
        new(
            dataset.Id,
            dataset.ProjectId,
            dataset.Name,
            dataset.Description,
            dataset.LanguageCode,
            dataset.Status.ToString(),
            dataset.LatestVersionNumber,
            draftVersionNumber,
            latestPublishedVersionNumber,
            dataset.CreatedAtUtc,
            dataset.UpdatedAtUtc);

    public static DatasetVersionDto ToDto(
        this DatasetVersion version,
        DatasetVersionStatistics statistics) =>
        new(
            version.Id,
            version.DatasetId,
            version.VersionNumber,
            version.Status.ToString(),
            version.Description,
            version.Source,
            version.License,
            version.SourceUrl,
            version.Citation,
            version.ContentRevision,
            statistics.DocumentCount,
            statistics.AssetCount,
            statistics.TotalCharacterCount,
            version.PublishedAtUtc,
            version.PublishedByUserId,
            version.DiscardedAtUtc,
            version.CreatedAtUtc,
            version.UpdatedAtUtc);

    public static DatasetDocumentSummaryDto ToSummaryDto(this DatasetDocument document) =>
        new(
            document.Id,
            document.DatasetVersionId,
            document.ExternalId,
            document.Title,
            document.CharacterCount,
            document.TextHash,
            document.CreatedAtUtc);

    public static DatasetDocumentDto ToDto(this DatasetDocument document) =>
        new(
            document.Id,
            document.DatasetVersionId,
            document.ExternalId,
            document.Title,
            document.CharacterCount,
            document.TextHash,
            document.Text,
            document.CreatedAtUtc);

    public static DatasetAssetDto ToDto(this DatasetAsset asset) =>
        new(
            asset.Id,
            asset.DatasetVersionId,
            asset.AssetType.ToString(),
            asset.FileName,
            asset.ContentType,
            asset.SizeBytes,
            asset.Sha256Hash,
            asset.StorageProvider,
            asset.CreatedAtUtc);

    public static DatasetValidationRunSummaryDto ToSummaryDto(this DatasetValidationRun run) =>
        new(
            run.Id,
            run.DatasetVersionId,
            run.RunNumber,
            run.Status.ToString(),
            run.ContentRevision,
            run.ErrorCount,
            run.WarningCount,
            run.IsTruncated,
            run.RunAtUtc,
            run.RunByUserId);

    public static DatasetValidationIssueDto ToDto(this DatasetValidationIssue issue) =>
        new(
            issue.Severity.ToString(),
            issue.Code,
            issue.Message,
            issue.DocumentId,
            issue.AssetId);

    public static DatasetValidationRunDto ToDto(
        this DatasetValidationRun run,
        IReadOnlyList<DatasetValidationIssue> issues) =>
        new(
            run.Id,
            run.DatasetVersionId,
            run.RunNumber,
            run.Status.ToString(),
            run.ContentRevision,
            run.DocumentCount,
            run.AssetCount,
            run.TotalCharacterCount,
            run.ErrorCount,
            run.WarningCount,
            run.IsTruncated,
            run.RunAtUtc,
            run.RunByUserId,
            issues.Select(issue => issue.ToDto()).ToArray());

    public static DatasetActivityDto ToDto(this DatasetActivity activity) =>
        new(
            activity.Id,
            activity.DatasetId,
            activity.ActorUserId,
            activity.Type.ToString(),
            activity.Summary,
            activity.CreatedAtUtc);

    public static DeletedDatasetDto ToDeletedDto(this Dataset dataset) =>
        new(
            dataset.Id,
            dataset.ProjectId,
            dataset.Name,
            dataset.Status.ToString(),
            dataset.LatestVersionNumber,
            dataset.CreatedAtUtc,
            dataset.DeletedAtUtc,
            dataset.DeletedByUserId);
}
