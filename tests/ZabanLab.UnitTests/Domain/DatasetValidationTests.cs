using System.Reflection;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.UnitTests.Domain;

public sealed class DatasetValidationTests
{
    private readonly Guid _versionId = Guid.CreateVersion7();
    private readonly Guid _userId = Guid.CreateVersion7();
    private readonly DateTimeOffset _runAt = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private DatasetValidationRun NewRun(
        Guid? versionId = null,
        int runNumber = 1,
        int contentRevision = 1,
        int documentCount = 2,
        int assetCount = 1,
        long totalCharacterCount = 1200,
        int errorCount = 0,
        int warningCount = 0,
        DateTimeOffset? runAtUtc = null,
        Guid? userId = null) =>
        DatasetValidationRun.Create(
            versionId ?? _versionId,
            runNumber,
            contentRevision,
            documentCount,
            assetCount,
            totalCharacterCount,
            errorCount,
            warningCount,
            runAtUtc ?? _runAt,
            userId ?? _userId);

    private DatasetValidationIssue NewIssue(
        Guid? runId = null,
        ValidationSeverity severity = ValidationSeverity.Error,
        string? code = DatasetValidationCodes.DocumentsEmpty,
        string? message = "No documents.",
        Guid? documentId = null,
        Guid? assetId = null) =>
        DatasetValidationIssue.Create(
            runId ?? Guid.CreateVersion7(),
            severity,
            code!,
            message!,
            documentId,
            assetId);

    [Fact]
    public void Create_WithNoErrors_IsPassedAndBindsRevisionSnapshots()
    {
        var run = NewRun(
            runNumber: 2,
            contentRevision: 5,
            documentCount: 3,
            assetCount: 2,
            totalCharacterCount: 12345,
            warningCount: 3);

        Assert.NotEqual(Guid.Empty, run.Id);
        Assert.Equal(_versionId, run.DatasetVersionId);
        Assert.Equal(2, run.RunNumber);
        Assert.Equal(5, run.ContentRevision);
        Assert.Equal(3, run.DocumentCount);
        Assert.Equal(2, run.AssetCount);
        Assert.Equal(12345, run.TotalCharacterCount);
        Assert.Equal(0, run.ErrorCount);
        Assert.Equal(3, run.WarningCount);
        Assert.Equal(ValidationRunStatus.Passed, run.Status);
        Assert.False(run.IsTruncated);
        Assert.Equal(_runAt, run.RunAtUtc);
        Assert.Equal(_userId, run.RunByUserId);
    }

    [Fact]
    public void Create_DerivesFailedStatusFromErrorCount()
    {
        var oneError = NewRun(errorCount: 1);
        var errorsAndWarnings = NewRun(errorCount: 2, warningCount: 4);

        Assert.Equal(ValidationRunStatus.Failed, oneError.Status);
        Assert.Equal(1, oneError.ErrorCount);
        Assert.Equal(0, oneError.WarningCount);
        Assert.Equal(ValidationRunStatus.Failed, errorsAndWarnings.Status);
        Assert.Equal(2, errorsAndWarnings.ErrorCount);
        Assert.Equal(4, errorsAndWarnings.WarningCount);
    }

    [Theory]
    [InlineData(500, 0, false)]
    [InlineData(250, 250, false)]
    [InlineData(0, 500, false)]
    [InlineData(501, 0, true)]
    [InlineData(500, 1, true)]
    [InlineData(0, 501, true)]
    [InlineData(400, 150, true)]
    public void Create_SetsTruncatedOnlyWhenTotalIssuesExceedStoredLimit(
        int errorCount,
        int warningCount,
        bool expectedTruncated)
    {
        var run = NewRun(errorCount: errorCount, warningCount: warningCount);

        Assert.Equal(DatasetValidationRun.StoredIssueLimit, 500);
        Assert.Equal(expectedTruncated, run.IsTruncated);
        Assert.Equal(errorCount, run.ErrorCount);
        Assert.Equal(warningCount, run.WarningCount);
        Assert.Equal(
            errorCount > 0 ? ValidationRunStatus.Failed : ValidationRunStatus.Passed,
            run.Status);
    }

    [Fact]
    public void Create_RejectsInvalidSnapshotInputs()
    {
        Assert.Throws<DomainValidationException>(() => NewRun(versionId: Guid.Empty));
        Assert.Throws<DomainValidationException>(() => NewRun(runNumber: 0));
        Assert.Throws<DomainValidationException>(() => NewRun(runNumber: -1));
        Assert.Throws<DomainValidationException>(() => NewRun(contentRevision: 0));
        Assert.Throws<DomainValidationException>(() => NewRun(contentRevision: -1));
        Assert.Throws<DomainValidationException>(() => NewRun(documentCount: -1));
        Assert.Throws<DomainValidationException>(() => NewRun(assetCount: -1));
        Assert.Throws<DomainValidationException>(() => NewRun(totalCharacterCount: -1));
        Assert.Throws<DomainValidationException>(() => NewRun(errorCount: -1));
        Assert.Throws<DomainValidationException>(() => NewRun(warningCount: -1));
        Assert.Throws<DomainValidationException>(() => NewRun(userId: Guid.Empty));
    }

    [Fact]
    public void Create_AllowsLargeCharacterSnapshot()
    {
        var run = NewRun(totalCharacterCount: 10_000_000_000L);

        Assert.Equal(10_000_000_000L, run.TotalCharacterCount);
    }

    [Fact]
    public void RunsAreImmutableAndKeepTheirBinding()
    {
        var first = NewRun(runNumber: 1, contentRevision: 3, errorCount: 1);
        var second = NewRun(runNumber: 2, contentRevision: 3, errorCount: 0);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(3, first.ContentRevision);
        Assert.Equal(3, second.ContentRevision);
        Assert.Equal(1, first.RunNumber);
        Assert.Equal(2, second.RunNumber);
        Assert.True(second.RunNumber > first.RunNumber);

        Assert.All(
            typeof(DatasetValidationRun).GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            property => Assert.True(property.SetMethod is null || property.SetMethod.IsPrivate));
        Assert.Null(typeof(DatasetValidationRun).GetMethod("Update"));
    }

    [Fact]
    public void Issue_TrimsCodeAndMessageAndStoresOptionalSnapshotIds()
    {
        var documentId = Guid.CreateVersion7();
        var issue = NewIssue(
            severity: ValidationSeverity.Warning,
            code: "  document.duplicate_text  ",
            message: "  Duplicate text.  ",
            documentId: documentId);

        Assert.NotEqual(Guid.Empty, issue.Id);
        Assert.Equal(ValidationSeverity.Warning, issue.Severity);
        Assert.Equal("document.duplicate_text", issue.Code);
        Assert.Equal("Duplicate text.", issue.Message);
        Assert.Equal(documentId, issue.DocumentId);
        Assert.Null(issue.AssetId);
    }

    [Fact]
    public void Issue_NormalizesEmptyGuidToNullAndAcceptsAssetReference()
    {
        var assetId = Guid.CreateVersion7();
        var issue = NewIssue(documentId: Guid.Empty, assetId: assetId);

        Assert.Null(issue.DocumentId);
        Assert.Equal(assetId, issue.AssetId);
    }

    [Fact]
    public void Issue_RejectsBothDocumentAndAssetReferences()
    {
        Assert.Throws<DomainValidationException>(() => NewIssue(
            documentId: Guid.CreateVersion7(),
            assetId: Guid.CreateVersion7()));
    }

    [Fact]
    public void Issue_RejectsMissingRunUnknownSeverityAndBlankFields()
    {
        Assert.Throws<DomainValidationException>(() => NewIssue(runId: Guid.Empty));
        Assert.Throws<DomainValidationException>(() => NewIssue(severity: (ValidationSeverity)999));
        Assert.Throws<DomainValidationException>(() => NewIssue(code: null));
        Assert.Throws<DomainValidationException>(() => NewIssue(code: "   "));
        Assert.Throws<DomainValidationException>(() => NewIssue(message: null));
        Assert.Throws<DomainValidationException>(() => NewIssue(message: "   "));
    }

    [Fact]
    public void Issue_EnforcesCodeAndMessageLengthLimits()
    {
        var maxIssue = NewIssue(
            code: new string('c', DatasetValidationIssue.CodeMaxLength),
            message: new string('m', DatasetValidationIssue.MessageMaxLength));

        Assert.Equal(DatasetValidationIssue.CodeMaxLength, maxIssue.Code.Length);
        Assert.Equal(DatasetValidationIssue.MessageMaxLength, maxIssue.Message.Length);

        Assert.Throws<DomainValidationException>(() =>
            NewIssue(code: new string('c', DatasetValidationIssue.CodeMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() =>
            NewIssue(message: new string('m', DatasetValidationIssue.MessageMaxLength + 1)));
    }

    [Fact]
    public void Issue_IsImmutable()
    {
        Assert.All(
            typeof(DatasetValidationIssue).GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            property => Assert.True(property.SetMethod is null || property.SetMethod.IsPrivate));
        Assert.Null(typeof(DatasetValidationIssue).GetMethod("Update"));
    }

    [Fact]
    public void ValidationCodes_MatchApprovedStableStrings()
    {
        var expected = new Dictionary<string, string>
        {
            [nameof(DatasetValidationCodes.DocumentsEmpty)] = "documents.empty",
            [nameof(DatasetValidationCodes.DocumentIntegrityMismatch)] = "document.integrity_mismatch",
            [nameof(DatasetValidationCodes.DocumentControlCharacter)] = "document.control_character",
            [nameof(DatasetValidationCodes.DocumentTooLong)] = "document.too_long",
            [nameof(DatasetValidationCodes.DocumentDuplicateText)] = "document.duplicate_text",
            [nameof(DatasetValidationCodes.MetadataSourceMissing)] = "metadata.source_missing",
            [nameof(DatasetValidationCodes.MetadataLicenseMissing)] = "metadata.license_missing",
            [nameof(DatasetValidationCodes.MetadataSourceUrlInvalid)] = "metadata.source_url_invalid",
            [nameof(DatasetValidationCodes.MetadataLanguageMissing)] = "metadata.language_missing",
            [nameof(DatasetValidationCodes.MetadataCitationMissing)] = "metadata.citation_missing",
            [nameof(DatasetValidationCodes.AssetStorageMissing)] = "asset.storage_missing",
            [nameof(DatasetValidationCodes.AssetSizeMismatch)] = "asset.size_mismatch",
            [nameof(DatasetValidationCodes.AssetHashMismatch)] = "asset.hash_mismatch"
        };

        foreach (var pair in expected)
        {
            var field = typeof(DatasetValidationCodes).GetField(pair.Key);
            Assert.NotNull(field);
            Assert.Equal(pair.Value, field.GetValue(null));
        }

        var actualCodes = expected.Keys
            .Select(name => (string)typeof(DatasetValidationCodes).GetField(name)!.GetValue(null)!)
            .ToArray();
        Assert.Equal(expected.Count, actualCodes.Distinct(StringComparer.Ordinal).Count());
    }
}
