namespace ZabanLab.Application.Modules.Datasets.Contracts;

/// <summary>
/// Application-level upload limits. Infrastructure binds these from Storage configuration
/// in Milestone 3 and validates that configuration at startup.
/// </summary>
public sealed class DatasetAssetUploadOptions
{
    public const long DefaultMaxFileSizeBytes = 50L * 1024 * 1024;

    public static readonly string[] DefaultAllowedExtensions =
        [".csv", ".tsv", ".json", ".jsonl", ".txt", ".md", ".zip"];

    public long MaxFileSizeBytes { get; init; } = DefaultMaxFileSizeBytes;

    public IReadOnlySet<string> AllowedExtensions { get; init; } =
        new HashSet<string>(DefaultAllowedExtensions, StringComparer.OrdinalIgnoreCase);

    public static DatasetAssetUploadOptions Default => new();
}
