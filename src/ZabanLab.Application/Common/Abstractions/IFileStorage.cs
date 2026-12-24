namespace ZabanLab.Application.Common.Abstractions;

/// <summary>
/// Stores original source files outside PostgreSQL. Implemented in Infrastructure.
/// Storage keys are internal provider values and never appear in API DTOs or errors.
/// </summary>
public interface IFileStorage
{
    string ProviderName { get; }

    Task<StoredFile> SaveAsync(
        Stream content,
        FileStorageWriteOptions options,
        CancellationToken cancellationToken = default);

    Task<FileStorageInfo?> GetInfoAsync(
        string storageKey,
        CancellationToken cancellationToken = default);

    Task<FileStorageContent?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string storageKey,
        CancellationToken cancellationToken = default);
}

public sealed record FileStorageWriteOptions(
    string Extension,
    string ContentType,
    long MaxBytes);

public sealed record StoredFile(
    string StorageKey,
    string ProviderName,
    long SizeBytes,
    string Sha256Hash);

public sealed record FileStorageInfo(
    long SizeBytes,
    string ContentType,
    string? Sha256Hash);

public sealed record FileStorageContent(
    Stream Content,
    string ContentType,
    long SizeBytes);
