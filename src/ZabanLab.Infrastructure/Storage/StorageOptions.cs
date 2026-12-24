using ZabanLab.Application.Modules.Datasets.Contracts;

namespace ZabanLab.Infrastructure.Storage;

/// <summary>
/// Local file storage configuration. Values are validated at host startup.
/// </summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string Provider { get; set; } = LocalFileStorage.ProviderNameValue;

    public string LocalRoot { get; set; } = "App_Data/storage";

    public long MaxFileSizeBytes { get; set; } = DatasetAssetUploadOptions.DefaultMaxFileSizeBytes;

    public string[] AllowedExtensions { get; set; } =
        DatasetAssetUploadOptions.DefaultAllowedExtensions.ToArray();

    public double OrphanGraceHours { get; set; } = 24;
}
