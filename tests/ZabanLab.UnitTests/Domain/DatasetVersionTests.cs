using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.UnitTests.Domain;

public sealed class DatasetVersionTests
{
    private readonly Guid _datasetId = Guid.CreateVersion7();
    private readonly Guid _userId = Guid.CreateVersion7();
    private readonly DateTimeOffset _at = new(2026, 12, 24, 11, 0, 0, TimeSpan.Zero);

    private DatasetVersion NewDraft() => DatasetVersion.CreateDraft(_datasetId, 1);

    [Fact]
    public void CreateDraft_StartsAtRevisionOneWithEmptyOptionalMetadata()
    {
        var version = NewDraft();

        Assert.Equal(_datasetId, version.DatasetId);
        Assert.Equal(1, version.VersionNumber);
        Assert.Equal(DatasetVersionStatus.Draft, version.Status);
        Assert.Equal(1, version.ContentRevision);
        Assert.Null(version.Description);
        Assert.Null(version.Source);
        Assert.Null(version.License);
        Assert.Null(version.SourceUrl);
        Assert.Null(version.Citation);
        Assert.Null(version.PublishedAtUtc);
        Assert.Null(version.PublishedByUserId);
        Assert.Null(version.DiscardedAtUtc);
        Assert.NotEqual(Guid.Empty, version.Id);
    }

    [Fact]
    public void CreateDraft_TrimsOptionalMetadataAndValidatesSourceUrl()
    {
        var version = DatasetVersion.CreateDraft(
            _datasetId,
            2,
            "  Notes  ",
            "  Source  ",
            "  MIT  ",
            "  https://example.org/data  ",
            "  Citation  ");

        Assert.Equal(2, version.VersionNumber);
        Assert.Equal("Notes", version.Description);
        Assert.Equal("Source", version.Source);
        Assert.Equal("MIT", version.License);
        Assert.Equal("https://example.org/data", version.SourceUrl);
        Assert.Equal("Citation", version.Citation);
    }

    [Fact]
    public void CreateDraft_RejectsInvalidIdentityAndVersionNumber()
    {
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(Guid.Empty, 1));
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(_datasetId, 0));
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(_datasetId, -1));
    }

    [Fact]
    public void CreateDraft_RejectsOversizedMetadata()
    {
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(
            _datasetId, 1, new string('a', DatasetVersion.DescriptionMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(
            _datasetId, 1, source: new string('a', DatasetVersion.SourceMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(
            _datasetId, 1, license: new string('a', DatasetVersion.LicenseMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(
            _datasetId, 1, citation: new string('a', DatasetVersion.CitationMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() => DatasetVersion.CreateDraft(
            _datasetId, 1, sourceUrl: new string('a', DatasetVersion.SourceUrlMaxLength + 1)));
    }

    [Fact]
    public void CreateDraft_AcceptsMaximumMetadataLengths()
    {
        var url = "https://example.com/" + new string('a', 480);

        var version = DatasetVersion.CreateDraft(
            _datasetId,
            1,
            new string('a', DatasetVersion.DescriptionMaxLength),
            new string('b', DatasetVersion.SourceMaxLength),
            new string('c', DatasetVersion.LicenseMaxLength),
            url,
            new string('d', DatasetVersion.CitationMaxLength));

        Assert.Equal(DatasetVersion.DescriptionMaxLength, version.Description!.Length);
        Assert.Equal(DatasetVersion.SourceMaxLength, version.Source!.Length);
        Assert.Equal(DatasetVersion.LicenseMaxLength, version.License!.Length);
        Assert.Equal(500, version.SourceUrl!.Length);
        Assert.Equal(DatasetVersion.CitationMaxLength, version.Citation!.Length);
    }

    [Theory]
    [InlineData("example.org/data")]
    [InlineData("/relative/path")]
    [InlineData("ftp://example.org/data")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://")]
    [InlineData("https://exa mple.org")]
    [InlineData("file:///tmp/data")]
    public void SourceUrl_MustBeAbsoluteHttpOrHttps(string sourceUrl)
    {
        Assert.Throws<DomainValidationException>(() =>
            DatasetVersion.CreateDraft(_datasetId, 1, sourceUrl: sourceUrl));
    }

    [Fact]
    public void OptionalMetadata_BlankValuesBecomeNull()
    {
        var version = DatasetVersion.CreateDraft(
            _datasetId, 1, "   ", "   ", "   ", "   ", "   ");

        Assert.Null(version.Description);
        Assert.Null(version.Source);
        Assert.Null(version.License);
        Assert.Null(version.SourceUrl);
        Assert.Null(version.Citation);
    }

    [Fact]
    public void UpdateMetadata_ReturnsFalseAndKeepsRevision_WhenTrimmedValuesMatch()
    {
        var version = DatasetVersion.CreateDraft(
            _datasetId, 1, "Notes", "Source", "MIT", "https://example.org/data", "Citation");

        var changed = version.UpdateMetadata(
            " Notes ", " Source ", " MIT ", " https://example.org/data ", " Citation ");

        Assert.False(changed);
        Assert.Equal(1, version.ContentRevision);
        Assert.Equal("Notes", version.Description);
        Assert.Equal("Source", version.Source);
        Assert.Equal("MIT", version.License);
        Assert.Equal("https://example.org/data", version.SourceUrl);
        Assert.Equal("Citation", version.Citation);
    }

    [Fact]
    public void UpdateMetadata_IncrementsRevisionExactlyOncePerStoredChange()
    {
        var version = NewDraft();

        Assert.True(version.UpdateMetadata("Notes", null, null, null, null));
        Assert.Equal(2, version.ContentRevision);

        Assert.False(version.UpdateMetadata("Notes", null, null, null, null));
        Assert.Equal(2, version.ContentRevision);

        Assert.True(version.UpdateMetadata("Notes", "Source", "MIT", "https://example.org", "Citation"));
        Assert.Equal(3, version.ContentRevision);
        Assert.Equal("Source", version.Source);
        Assert.Equal("MIT", version.License);
        Assert.Equal("https://example.org", version.SourceUrl);
        Assert.Equal("Citation", version.Citation);

        Assert.True(version.UpdateMetadata(null, "Source", "MIT", "https://example.org", "Citation"));
        Assert.Equal(4, version.ContentRevision);
        Assert.Null(version.Description);

        Assert.True(version.UpdateMetadata(null, null, "MIT", "https://example.org", "Citation"));
        Assert.Equal(5, version.ContentRevision);
    }

    [Fact]
    public void UpdateMetadata_InvalidInputLeavesStoredValuesAndRevisionUnchanged()
    {
        var version = DatasetVersion.CreateDraft(
            _datasetId, 1, "Notes", "Source", "MIT", "https://example.org", "Citation");

        Assert.Throws<DomainValidationException>(() =>
            version.UpdateMetadata(new string('a', DatasetVersion.DescriptionMaxLength + 1),
                "Changed", null, null, null));
        Assert.Throws<DomainValidationException>(() =>
            version.UpdateMetadata("Notes", "Source", "MIT", "ftp://example.org", "Citation"));

        Assert.Equal(1, version.ContentRevision);
        Assert.Equal("Notes", version.Description);
        Assert.Equal("Source", version.Source);
        Assert.Equal("MIT", version.License);
        Assert.Equal("https://example.org", version.SourceUrl);
        Assert.Equal("Citation", version.Citation);
    }

    [Fact]
    public void RegisterContentChange_IncrementsRevisionExactlyOnce()
    {
        var version = NewDraft();

        version.RegisterContentChange();
        Assert.Equal(2, version.ContentRevision);

        version.RegisterContentChange();
        Assert.Equal(3, version.ContentRevision);
        Assert.Equal(DatasetVersionStatus.Draft, version.Status);
    }

    [Fact]
    public void MarkPublished_FreezesVersionAtCurrentRevision()
    {
        var version = NewDraft();
        version.RegisterContentChange();

        version.MarkPublished(_at, _userId);

        Assert.Equal(DatasetVersionStatus.Published, version.Status);
        Assert.Equal(_at, version.PublishedAtUtc);
        Assert.Equal(_userId, version.PublishedByUserId);
        Assert.Null(version.DiscardedAtUtc);
        Assert.Equal(2, version.ContentRevision);
    }

    [Fact]
    public void Published_RejectsEveryMutation()
    {
        var version = NewDraft();
        version.MarkPublished(_at, _userId);

        Assert.Throws<DomainException>(() => version.UpdateMetadata("Notes", null, null, null, null));
        Assert.Throws<DomainException>(() => version.RegisterContentChange());
        Assert.Throws<DomainException>(() => version.MarkPublished(_at.AddMinutes(1), _userId));
        Assert.Throws<DomainException>(() => version.MarkDiscarded(_at.AddMinutes(1)));

        Assert.Equal(DatasetVersionStatus.Published, version.Status);
        Assert.Equal(1, version.ContentRevision);
        Assert.Equal(_at, version.PublishedAtUtc);
        Assert.Equal(_userId, version.PublishedByUserId);
        Assert.Null(version.DiscardedAtUtc);
    }

    [Fact]
    public void MarkPublished_RequiresDraftAndUser()
    {
        var draft = NewDraft();

        Assert.Throws<DomainValidationException>(() => draft.MarkPublished(_at, Guid.Empty));
        Assert.Equal(DatasetVersionStatus.Draft, draft.Status);
        Assert.Null(draft.PublishedAtUtc);
        Assert.Equal(1, draft.ContentRevision);

        var discarded = NewDraft();
        discarded.MarkDiscarded(_at);
        Assert.Throws<DomainException>(() => discarded.MarkPublished(_at, _userId));
        Assert.Throws<DomainException>(() => discarded.MarkDiscarded(_at));
    }

    [Fact]
    public void MarkDiscarded_FreezesVersionAtCurrentRevision()
    {
        var version = NewDraft();

        version.MarkDiscarded(_at);

        Assert.Equal(DatasetVersionStatus.Discarded, version.Status);
        Assert.Equal(_at, version.DiscardedAtUtc);
        Assert.Null(version.PublishedAtUtc);
        Assert.Null(version.PublishedByUserId);
        Assert.Equal(1, version.ContentRevision);

        Assert.Throws<DomainException>(() => version.UpdateMetadata("Notes", null, null, null, null));
        Assert.Throws<DomainException>(() => version.RegisterContentChange());
        Assert.Throws<DomainException>(() => version.MarkPublished(_at, _userId));
        Assert.Throws<DomainException>(() => version.MarkDiscarded(_at.AddMinutes(1)));
        Assert.Equal(1, version.ContentRevision);
    }
}
