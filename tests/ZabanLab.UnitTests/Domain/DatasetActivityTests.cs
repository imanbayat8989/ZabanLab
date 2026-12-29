using System.Reflection;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.UnitTests.Domain;

public sealed class DatasetActivityTests
{
    private readonly Guid _datasetId = Guid.CreateVersion7();
    private readonly Guid _actorId = Guid.CreateVersion7();
    private readonly DateTimeOffset _at = new(2026, 12, 24, 13, 0, 0, TimeSpan.Zero);

    private DatasetActivity NewActivity(
        Guid? datasetId = null,
        Guid? actorId = null,
        DatasetActivityType type = DatasetActivityType.DatasetCreated,
        string? summary = "  Dataset created.  ") =>
        DatasetActivity.Create(
            datasetId ?? _datasetId,
            actorId ?? _actorId,
            type,
            summary!,
            _at);

    [Fact]
    public void Create_TrimsSummaryAndPreservesAuditFields()
    {
        var activity = NewActivity();

        Assert.NotEqual(Guid.Empty, activity.Id);
        Assert.Equal(_datasetId, activity.DatasetId);
        Assert.Equal(_actorId, activity.ActorUserId);
        Assert.Equal(DatasetActivityType.DatasetCreated, activity.Type);
        Assert.Equal("Dataset created.", activity.Summary);
        Assert.Equal(_at, activity.CreatedAtUtc);
    }

    [Fact]
    public void Create_AcceptsEveryActivityTypeIncludingDocumentUpdated()
    {
        var types = Enum.GetValues<DatasetActivityType>();

        Assert.Contains(DatasetActivityType.DocumentUpdated, types);
        Assert.Equal(15, types.Length);

        foreach (var type in types)
        {
            var activity = NewActivity(type: type);

            Assert.Equal(type, activity.Type);
        }

        var documentUpdated = NewActivity(
            type: DatasetActivityType.DocumentUpdated,
            summary: "  Document updated in version 1.  ");
        Assert.Equal(DatasetActivityType.DocumentUpdated, documentUpdated.Type);
        Assert.Equal("Document updated in version 1.", documentUpdated.Summary);
    }

    [Fact]
    public void Create_NormalizesEmptyOrMissingActorToNull()
    {
        var nullActor = DatasetActivity.Create(
            _datasetId,
            null,
            DatasetActivityType.VersionCreated,
            "Version created.",
            _at);
        var emptyActor = DatasetActivity.Create(
            _datasetId,
            Guid.Empty,
            DatasetActivityType.DatasetDeleted,
            "Dataset deleted.",
            _at);

        Assert.Null(nullActor.ActorUserId);
        Assert.Null(emptyActor.ActorUserId);
    }

    [Fact]
    public void Create_RejectsMissingDatasetAndUnknownType()
    {
        Assert.Throws<DomainValidationException>(() => NewActivity(datasetId: Guid.Empty));
        Assert.Throws<DomainValidationException>(() => NewActivity(type: (DatasetActivityType)999));
    }

    [Fact]
    public void Create_RejectsBlankAndOversizedSummary()
    {
        Assert.Throws<DomainValidationException>(() => NewActivity(summary: null));
        Assert.Throws<DomainValidationException>(() => NewActivity(summary: "   "));
        Assert.Throws<DomainValidationException>(() =>
            NewActivity(summary: new string('s', DatasetActivity.SummaryMaxLength + 1)));

        var maxSummary = new string('s', DatasetActivity.SummaryMaxLength);
        var paddedMaximum = NewActivity(summary: "  " + maxSummary + "  ");
        Assert.Equal(maxSummary, paddedMaximum.Summary);
        Assert.Equal(DatasetActivity.SummaryMaxLength, paddedMaximum.Summary.Length);
    }

    [Fact]
    public void Activity_IsAppendOnlyAndImmutable()
    {
        Assert.All(
            typeof(DatasetActivity).GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            property => Assert.True(property.SetMethod is null || property.SetMethod.IsPrivate));
        Assert.Null(typeof(DatasetActivity).GetMethod("Update"));
        Assert.Null(typeof(DatasetActivity).GetMethod("Delete"));
    }
}
