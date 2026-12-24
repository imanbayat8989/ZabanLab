using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.UnitTests.Domain;

public sealed class DatasetTests
{
    private readonly Guid _projectId = Guid.CreateVersion7();
    private readonly Guid _actorId = Guid.CreateVersion7();
    private readonly DateTimeOffset _at = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private Dataset NewDataset() =>
        Dataset.Create(_projectId, "  Persian Corpus  ", "  First release  ", "fa");

    private Dataset DatasetInStatus(DatasetStatus status)
    {
        var dataset = NewDataset();

        if (status is DatasetStatus.Active or DatasetStatus.Deprecated or DatasetStatus.Archived)
        {
            dataset.MarkActive();
        }

        if (status is DatasetStatus.Deprecated or DatasetStatus.Archived)
        {
            dataset.Deprecate();
        }

        if (status == DatasetStatus.Archived)
        {
            dataset.Archive();
        }

        return dataset;
    }

    [Fact]
    public void Create_TrimsMetadataAndStartsAsDraft()
    {
        var dataset = NewDataset();

        Assert.Equal(_projectId, dataset.ProjectId);
        Assert.Equal("Persian Corpus", dataset.Name);
        Assert.Equal("First release", dataset.Description);
        Assert.Equal(Dataset.DefaultLanguageCode, dataset.LanguageCode);
        Assert.Equal(DatasetStatus.Draft, dataset.Status);
        Assert.Equal(0, dataset.LatestVersionNumber);
        Assert.False(dataset.IsDeleted);
        Assert.Null(dataset.DeletedAtUtc);
        Assert.Null(dataset.DeletedByUserId);
        Assert.NotEqual(Guid.Empty, dataset.Id);
    }

    [Fact]
    public void Create_UsesDefaultLanguageAndNullForBlankOptionalValues()
    {
        var dataset = Dataset.Create(_projectId, "Corpus", "   ", "   ");

        Assert.Null(dataset.Description);
        Assert.Equal("fa", dataset.LanguageCode);
    }

    [Theory]
    [InlineData("FA-IR", "fa-ir")]
    [InlineData("  fa  ", "fa")]
    [InlineData("en-US", "en-us")]
    public void Create_NormalizesLanguageCode(string supplied, string expected)
    {
        var dataset = Dataset.Create(_projectId, "Corpus", null, supplied);

        Assert.Equal(expected, dataset.LanguageCode);
    }

    [Theory]
    [InlineData("f")]
    [InlineData("123")]
    [InlineData("fa_IR")]
    [InlineData("fa-")]
    [InlineData("fa--IR")]
    [InlineData("fa IR")]
    [InlineData("en-123456789")]
    public void Create_WithInvalidLanguageCode_Rejects(string languageCode)
    {
        Assert.Throws<DomainValidationException>(() =>
            Dataset.Create(_projectId, "Corpus", null, languageCode));
    }

    [Fact]
    public void Create_RejectsMissingOwnerNameAndOversizedValues()
    {
        Assert.Throws<DomainValidationException>(() =>
            Dataset.Create(Guid.Empty, "Corpus", null, "fa"));
        Assert.Throws<DomainValidationException>(() =>
            Dataset.Create(_projectId, "   ", null, "fa"));
        Assert.Throws<DomainValidationException>(() =>
            Dataset.Create(_projectId, new string('a', Dataset.NameMaxLength + 1), null, "fa"));
        Assert.Throws<DomainValidationException>(() =>
            Dataset.Create(
                _projectId,
                "Corpus",
                new string('a', Dataset.DescriptionMaxLength + 1),
                "fa"));
        Assert.Throws<DomainValidationException>(() =>
            Dataset.Create(_projectId, "Corpus", null, new string('a', Dataset.LanguageCodeMaxLength + 1)));

        var largest = Dataset.Create(
            _projectId,
            new string('a', Dataset.NameMaxLength),
            new string('b', Dataset.DescriptionMaxLength),
            "fa");
        Assert.Equal(Dataset.NameMaxLength, largest.Name.Length);
        Assert.Equal(Dataset.DescriptionMaxLength, largest.Description!.Length);
    }

    [Fact]
    public void UpdateMetadata_NormalizesValuesAndReportsRealChanges()
    {
        var dataset = Dataset.Create(_projectId, "Corpus", null, "fa");

        Assert.True(dataset.UpdateMetadata("  Corpus 2  ", "  Updated  ", " FA-IR "));
        Assert.Equal("Corpus 2", dataset.Name);
        Assert.Equal("Updated", dataset.Description);
        Assert.Equal("fa-ir", dataset.LanguageCode);

        Assert.False(dataset.UpdateMetadata(" Corpus 2 ", " Updated ", "fa-ir"));
        Assert.Equal("Corpus 2", dataset.Name);

        Assert.True(dataset.UpdateMetadata("Corpus 2", null, "fa-ir"));
        Assert.Null(dataset.Description);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpdateMetadata_IsAllowedOnlyInDraftOrActive(bool activate)
    {
        var dataset = NewDataset();
        if (activate)
        {
            dataset.MarkActive();
        }

        Assert.True(dataset.UpdateMetadata("Renamed", "Notes", "fa"));
        Assert.Equal("Renamed", dataset.Name);
    }

    [Theory]
    [InlineData(DatasetStatus.Deprecated)]
    [InlineData(DatasetStatus.Archived)]
    public void UpdateMetadata_IsRejectedInReadOnlyStatuses(DatasetStatus status)
    {
        var dataset = DatasetInStatus(status);

        Assert.Throws<DomainException>(() => dataset.UpdateMetadata("Renamed", null, "fa"));
    }

    [Fact]
    public void UpdateMetadata_InvalidInputLeavesStoredValuesUnchanged()
    {
        var dataset = NewDataset();

        Assert.Throws<DomainValidationException>(() => dataset.UpdateMetadata("   ", "New", "fa"));
        Assert.Throws<DomainValidationException>(() =>
            dataset.UpdateMetadata(new string('a', Dataset.NameMaxLength + 1), "New", "fa"));
        Assert.Throws<DomainValidationException>(() =>
            dataset.UpdateMetadata("Renamed", "New", "not a language!"));

        Assert.Equal("Persian Corpus", dataset.Name);
        Assert.Equal("First release", dataset.Description);
        Assert.Equal("fa", dataset.LanguageCode);
    }

    [Fact]
    public void AllocateNextVersionNumber_IsMonotonic()
    {
        var dataset = NewDataset();

        Assert.Equal(0, dataset.LatestVersionNumber);
        Assert.Equal(1, dataset.AllocateNextVersionNumber());
        Assert.Equal(2, dataset.AllocateNextVersionNumber());

        dataset.MarkActive();

        Assert.Equal(3, dataset.AllocateNextVersionNumber());
        Assert.Equal(3, dataset.LatestVersionNumber);
    }

    [Fact]
    public void MarkActive_OnlyAcceptsDraft()
    {
        var draft = NewDataset();
        draft.MarkActive();

        Assert.Equal(DatasetStatus.Active, draft.Status);
        Assert.Throws<DomainException>(() => draft.MarkActive());

        foreach (var status in new[] { DatasetStatus.Deprecated, DatasetStatus.Archived })
        {
            var dataset = DatasetInStatus(status);
            Assert.Throws<DomainException>(() => dataset.MarkActive());
        }
    }

    [Fact]
    public void Deprecate_OnlyAcceptsActive()
    {
        var draft = NewDataset();
        Assert.Throws<DomainException>(() => draft.Deprecate());
        Assert.Equal(DatasetStatus.Draft, draft.Status);

        draft.MarkActive();
        draft.Deprecate();
        Assert.Equal(DatasetStatus.Deprecated, draft.Status);
        Assert.Throws<DomainException>(() => draft.Deprecate());

        var archived = DatasetInStatus(DatasetStatus.Archived);
        Assert.Throws<DomainException>(() => archived.Deprecate());
    }

    [Fact]
    public void Deprecated_AllowsArchiveAndSoftDeleteButRejectsOtherMutations()
    {
        var dataset = DatasetInStatus(DatasetStatus.Deprecated);

        Assert.Throws<DomainException>(() => dataset.UpdateMetadata("Renamed", null, "fa"));
        Assert.Throws<DomainException>(() => dataset.AllocateNextVersionNumber());
        Assert.Throws<DomainException>(() => dataset.MarkActive());
        Assert.Throws<DomainException>(() => dataset.Deprecate());

        dataset.Archive();
        Assert.Equal(DatasetStatus.Archived, dataset.Status);

        var deletedLater = DatasetInStatus(DatasetStatus.Deprecated);
        deletedLater.MarkDeleted(_at, _actorId);
        Assert.Equal(DatasetStatus.Deprecated, deletedLater.Status);
        Assert.True(deletedLater.IsDeleted);
    }

    [Theory]
    [InlineData(DatasetStatus.Draft)]
    [InlineData(DatasetStatus.Active)]
    [InlineData(DatasetStatus.Deprecated)]
    public void Archive_IsAllowedFromDraftActiveAndDeprecated(DatasetStatus from)
    {
        var dataset = DatasetInStatus(from);

        dataset.Archive();

        Assert.Equal(DatasetStatus.Archived, dataset.Status);
    }

    [Fact]
    public void Archived_IsTerminalButCanBeSoftDeleted()
    {
        var dataset = DatasetInStatus(DatasetStatus.Archived);

        Assert.Throws<DomainException>(() => dataset.Archive());
        Assert.Throws<DomainException>(() => dataset.MarkActive());
        Assert.Throws<DomainException>(() => dataset.Deprecate());
        Assert.Throws<DomainException>(() => dataset.UpdateMetadata("Renamed", null, "fa"));
        Assert.Throws<DomainException>(() => dataset.AllocateNextVersionNumber());

        dataset.MarkDeleted(_at, _actorId);

        Assert.True(dataset.IsDeleted);
        Assert.Equal(DatasetStatus.Archived, dataset.Status);
        Assert.Equal(_at, dataset.DeletedAtUtc);
        Assert.Equal(_actorId, dataset.DeletedByUserId);
    }

    [Theory]
    [InlineData(DatasetStatus.Draft)]
    [InlineData(DatasetStatus.Active)]
    [InlineData(DatasetStatus.Deprecated)]
    [InlineData(DatasetStatus.Archived)]
    public void MarkDeleted_WorksFromEveryStatusAndBlocksAllMutations(DatasetStatus status)
    {
        var dataset = DatasetInStatus(status);

        dataset.MarkDeleted(_at, _actorId);

        Assert.True(dataset.IsDeleted);
        Assert.Equal(status, dataset.Status);
        Assert.Equal(_at, dataset.DeletedAtUtc);
        Assert.Equal(_actorId, dataset.DeletedByUserId);

        Assert.Throws<DomainException>(() => dataset.MarkDeleted(_at, _actorId));
        Assert.Throws<DomainException>(() => dataset.UpdateMetadata("Renamed", null, "fa"));
        Assert.Throws<DomainException>(() => dataset.AllocateNextVersionNumber());
        Assert.Throws<DomainException>(() => dataset.MarkActive());
        Assert.Throws<DomainException>(() => dataset.Deprecate());
        Assert.Throws<DomainException>(() => dataset.Archive());
    }

    [Fact]
    public void MarkDeleted_NormalizesEmptyActorToNull()
    {
        var dataset = NewDataset();

        dataset.MarkDeleted(_at, Guid.Empty);

        Assert.True(dataset.IsDeleted);
        Assert.Null(dataset.DeletedByUserId);
    }

    [Theory]
    [InlineData(DatasetStatus.Deprecated)]
    [InlineData(DatasetStatus.Archived)]
    public void AllocateNextVersionNumber_IsRejectedForReadOnlyStatuses(DatasetStatus status)
    {
        var dataset = DatasetInStatus(status);

        Assert.Throws<DomainException>(() => dataset.AllocateNextVersionNumber());
        Assert.Equal(0, dataset.LatestVersionNumber);
    }
}
