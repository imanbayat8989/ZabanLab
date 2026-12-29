using System.Reflection;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.UnitTests.Domain;

public sealed class DatasetAssetTests
{
    private const string ValidHash =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private const string ValidKey = "assets/2026/12/0123456789abcdef0123456789abcdef.csv";

    private readonly Guid _versionId = Guid.CreateVersion7();

    private DatasetAsset NewAsset() => DatasetAsset.Create(
        _versionId,
        DatasetAssetType.CorpusFile,
        "  data.csv  ",
        "  text/csv; charset=utf-8  ",
        1234,
        ValidHash,
        "  local  ",
        ValidKey);

    [Fact]
    public void Create_ValidatesAndTrimsMetadata()
    {
        var asset = NewAsset();

        Assert.Equal(_versionId, asset.DatasetVersionId);
        Assert.Equal(DatasetAssetType.CorpusFile, asset.AssetType);
        Assert.Equal("data.csv", asset.FileName);
        Assert.Equal("text/csv; charset=utf-8", asset.ContentType);
        Assert.Equal(1234, asset.SizeBytes);
        Assert.Equal(ValidHash, asset.Sha256Hash);
        Assert.Equal("local", asset.StorageProvider);
        Assert.Equal(ValidKey, asset.StorageKey);
        Assert.NotEqual(Guid.Empty, asset.Id);
    }

    [Fact]
    public void Create_PreservesNonAsciiDisplayName()
    {
        var asset = DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            "  داده\u200Cنامه.csv  ",
            "text/csv; charset=utf-8",
            10,
            ValidHash,
            "local",
            ValidKey);

        Assert.Equal("داده\u200Cنامه.csv", asset.FileName);
    }

    [Fact]
    public void Create_RejectsInvalidIdentityAndAssetType()
    {
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            Guid.Empty, DatasetAssetType.CorpusFile, "data.csv", "text/csv", 1, ValidHash, "local", ValidKey));
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId, (DatasetAssetType)999, "data.csv", "text/csv", 1, ValidHash, "local", ValidKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("folder/data.csv")]
    [InlineData("folder\\data.csv")]
    [InlineData("bad\u0001name.csv")]
    public void Create_RejectsUnsafeOrEmptyFileName(string fileName)
    {
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId, DatasetAssetType.CorpusFile, fileName, "text/csv", 1, ValidHash, "local", ValidKey));
    }

    [Fact]
    public void Create_EnforcesFileNameContentTypeAndProviderLimits()
    {
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            new string('a', DatasetAsset.FileNameMaxLength + 1),
            "text/csv",
            1,
            ValidHash,
            "local",
            ValidKey));
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            "data.csv",
            "   ",
            1,
            ValidHash,
            "local",
            ValidKey));
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            "data.csv",
            new string('a', DatasetAsset.ContentTypeMaxLength + 1),
            1,
            ValidHash,
            "local",
            ValidKey));
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            "data.csv",
            "text/csv\nbad",
            1,
            ValidHash,
            "local",
            ValidKey));
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            "data.csv",
            "text/csv",
            1,
            ValidHash,
            "   ",
            ValidKey));
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            "data.csv",
            "text/csv",
            1,
            ValidHash,
            new string('p', DatasetAsset.StorageProviderMaxLength + 1),
            ValidKey));

        var maxAsset = DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            new string('f', DatasetAsset.FileNameMaxLength),
            new string('c', DatasetAsset.ContentTypeMaxLength),
            1,
            ValidHash,
            new string('p', DatasetAsset.StorageProviderMaxLength),
            ValidKey);
        Assert.Equal(DatasetAsset.FileNameMaxLength, maxAsset.FileName.Length);
        Assert.Equal(DatasetAsset.ContentTypeMaxLength, maxAsset.ContentType.Length);
        Assert.Equal(DatasetAsset.StorageProviderMaxLength, maxAsset.StorageProvider.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsNonPositiveSize(long sizeBytes)
    {
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId, DatasetAssetType.CorpusFile, "data.csv", "text/csv", sizeBytes, ValidHash, "local", ValidKey));
    }

    [Fact]
    public void Create_AcceptsPositiveSizes()
    {
        var asset = DatasetAsset.Create(
            _versionId, DatasetAssetType.CorpusFile, "data.csv", "text/csv", long.MaxValue, ValidHash, "local", ValidKey);

        Assert.Equal(long.MaxValue, asset.SizeBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")]
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Create_RejectsInvalidSha256Hash(string hash)
    {
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId, DatasetAssetType.CorpusFile, "data.csv", "text/csv", 1, hash, "local", ValidKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-key")]
    [InlineData("/assets/2026/12/0123456789abcdef0123456789abcdef.csv")]
    [InlineData("assets/../2026/12/0123456789abcdef0123456789abcdef.csv")]
    [InlineData("assets\\2026\\12\\0123456789abcdef0123456789abcdef.csv")]
    [InlineData("assets/2026/12/0123456789abcdef0123456789abcdef.csv\u0000")]
    [InlineData("assets/2026/12/0123456789abcdef0123456789abcdef.csv ")]
    [InlineData("assets/2026/12/0123456789ABCDEF0123456789ABCDEF.csv")]
    [InlineData("assets/26/12/0123456789abcdef0123456789abcdef.csv")]
    [InlineData("assets/2026/12/0123456789abcdef0123456789abcdef")]
    [InlineData("assets/2026/12/0123456789abcdef0123456789abcdef.toolongext1")]
    [InlineData("assets/2026/12/0123456789abcdef0123456789abcdef.csv:stream")]
    public void Create_RejectsMalformedOrUnsafeStorageKey(string storageKey)
    {
        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId, DatasetAssetType.CorpusFile, "data.csv", "text/csv", 1, ValidHash, "local", storageKey));
    }

    [Fact]
    public void Create_RejectsOversizedStorageKey()
    {
        var storageKey = "assets/2026/12/" + new string('a', DatasetAsset.StorageKeyMaxLength);

        Assert.Throws<DomainValidationException>(() => DatasetAsset.Create(
            _versionId, DatasetAssetType.CorpusFile, "data.csv", "text/csv", 1, ValidHash, "local", storageKey));
    }

    [Fact]
    public void Create_AcceptsProviderKeyPattern()
    {
        var asset = DatasetAsset.Create(
            _versionId,
            DatasetAssetType.CorpusFile,
            "data.jsonl",
            "application/x-ndjson",
            1,
            ValidHash,
            "local",
            "assets/2026/01/0123456789abcdef0123456789abcdef.jsonl");

        Assert.Equal("assets/2026/01/0123456789abcdef0123456789abcdef.jsonl", asset.StorageKey);
    }

    [Fact]
    public void Asset_HasNoSoftDeleteFlagOrPublicMutationApi()
    {
        var type = typeof(DatasetAsset);

        Assert.Null(type.GetProperty("IsDeleted"));
        Assert.Null(type.GetProperty("DeletedAtUtc"));
        Assert.Null(type.GetProperty("DeletedByUserId"));
        Assert.Null(type.GetMethod("Update"));
        Assert.Null(type.GetMethod("Delete"));
        Assert.All(
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            property => Assert.True(property.SetMethod is null || property.SetMethod.IsPrivate));
    }
}
