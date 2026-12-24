using System.Text;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.UnitTests.Domain;

public sealed class DatasetDocumentTests
{
    private readonly Guid _versionId = Guid.CreateVersion7();

    [Fact]
    public void Create_PreservesExactTextWithoutNormalizationOrTrimming()
    {
        const string text = "  سلام\u200Cدنیا\r\n<html>متن</html>  ";
        var document = DatasetDocument.Create(_versionId, text);

        Assert.Equal(_versionId, document.DatasetVersionId);
        Assert.Equal(text, document.Text);
        Assert.Equal(text.Length, document.CharacterCount);
        Assert.Equal(64, document.TextHash.Length);
        Assert.Equal(document.TextHash.ToLowerInvariant(), document.TextHash);
        Assert.Equal(DatasetDocument.ComputeTextHash(text), document.TextHash);
        Assert.NotEqual(
            document.TextHash,
            DatasetDocument.ComputeTextHash(text.Replace("\u200C", string.Empty, StringComparison.Ordinal)));
        Assert.NotEqual(Guid.Empty, document.Id);
    }

    [Fact]
    public void ComputeTextHash_IsLowercaseSha256OverUtf8Bytes()
    {
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            DatasetDocument.ComputeTextHash("abc"));
        Assert.Equal(64, DatasetDocument.ComputeTextHash("سلام").Length);
        Assert.True(DatasetDocument.ComputeTextHash("سلام").All(c => !char.IsUpper(c)));
    }

    [Fact]
    public void Create_TrimsOptionalFieldsAndStoresBlankAsNull()
    {
        var withValues = DatasetDocument.Create(_versionId, "متن", "  ext-1  ", "  Title  ");
        var withBlanks = DatasetDocument.Create(_versionId, "متن", "   ", "   ");

        Assert.Equal("ext-1", withValues.ExternalId);
        Assert.Equal("Title", withValues.Title);
        Assert.Null(withBlanks.ExternalId);
        Assert.Null(withBlanks.Title);
    }

    [Fact]
    public void Create_RequiresVersionAndNonBlankText()
    {
        Assert.Throws<DomainValidationException>(() => DatasetDocument.Create(Guid.Empty, "text"));
        Assert.Throws<DomainValidationException>(() => DatasetDocument.Create(_versionId, null!));
        Assert.Throws<DomainValidationException>(() => DatasetDocument.Create(_versionId, string.Empty));
        Assert.Throws<DomainValidationException>(() => DatasetDocument.Create(_versionId, "   \t\r\n "));
    }

    [Fact]
    public void Create_EnforcesFieldLimits()
    {
        var maxText = new string('a', DatasetDocument.TextMaxLength);
        var maxDocument = DatasetDocument.Create(
            _versionId,
            maxText,
            new string('e', DatasetDocument.ExternalIdMaxLength),
            new string('t', DatasetDocument.TitleMaxLength));

        Assert.Equal(DatasetDocument.TextMaxLength, maxDocument.CharacterCount);
        Assert.Throws<DomainValidationException>(() =>
            DatasetDocument.Create(_versionId, maxText + "a"));
        Assert.Throws<DomainValidationException>(() =>
            DatasetDocument.Create(
                _versionId,
                "text",
                new string('e', DatasetDocument.ExternalIdMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() =>
            DatasetDocument.Create(
                _versionId,
                "text",
                title: new string('t', DatasetDocument.TitleMaxLength + 1)));
    }

    [Fact]
    public void Update_ReplacesAllEditableFieldsAndRecalculatesCountAndHash()
    {
        var document = DatasetDocument.Create(_versionId, "old text", "old-ext", "Old title");
        const string newText = "  متن\u200Cجدید  ";

        var changed = document.Update(" new-ext ", " New title ", newText);

        Assert.True(changed);
        Assert.Equal(_versionId, document.DatasetVersionId);
        Assert.Equal("new-ext", document.ExternalId);
        Assert.Equal("New title", document.Title);
        Assert.Equal(newText, document.Text);
        Assert.Equal(newText.Length, document.CharacterCount);
        Assert.Equal(DatasetDocument.ComputeTextHash(newText), document.TextHash);
    }

    [Fact]
    public void Update_ClearsOptionalFieldsAndReturnsFalseWhenValuesMatch()
    {
        var document = DatasetDocument.Create(_versionId, "same text", "ext", "Title");

        Assert.False(document.Update(" ext ", " Title ", "same text"));
        Assert.Equal("ext", document.ExternalId);
        Assert.Equal("Title", document.Title);
        Assert.Equal(DatasetDocument.ComputeTextHash("same text"), document.TextHash);

        Assert.True(document.Update(null, null, "same text"));
        Assert.Null(document.ExternalId);
        Assert.Null(document.Title);
        Assert.Equal("same text", document.Text);
        Assert.Equal(DatasetDocument.ComputeTextHash("same text"), document.TextHash);

        Assert.False(document.Update(null, null, "same text"));
    }

    [Fact]
    public void Update_TreatsWhitespaceInTextAsRealChangeWithoutTrimming()
    {
        var document = DatasetDocument.Create(_versionId, "text", "ext", "Title");

        var changed = document.Update("ext", "Title", " text ");

        Assert.True(changed);
        Assert.Equal(" text ", document.Text);
        Assert.Equal(6, document.CharacterCount);
        Assert.Equal(DatasetDocument.ComputeTextHash(" text "), document.TextHash);
        Assert.NotEqual(DatasetDocument.ComputeTextHash("text"), document.TextHash);
    }

    [Fact]
    public void Update_InvalidValuesLeaveDocumentUnchanged()
    {
        var document = DatasetDocument.Create(_versionId, "original", "ext", "Title");
        var originalHash = document.TextHash;

        Assert.Throws<DomainValidationException>(() => document.Update("new-ext", "New", "   "));
        Assert.Throws<DomainValidationException>(() =>
            document.Update("new-ext", "New", new string('a', DatasetDocument.TextMaxLength + 1)));
        Assert.Throws<DomainValidationException>(() =>
            document.Update(new string('e', DatasetDocument.ExternalIdMaxLength + 1), "New", "new"));
        Assert.Throws<DomainValidationException>(() =>
            document.Update("new-ext", new string('t', DatasetDocument.TitleMaxLength + 1), "new"));

        Assert.Equal(_versionId, document.DatasetVersionId);
        Assert.Equal("original", document.Text);
        Assert.Equal("ext", document.ExternalId);
        Assert.Equal("Title", document.Title);
        Assert.Equal(8, document.CharacterCount);
        Assert.Equal(originalHash, document.TextHash);
    }
}
