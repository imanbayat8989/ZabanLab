using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Infrastructure.Persistence;

namespace ZabanLab.Infrastructure.Storage;

public sealed record OrphanCleanupResult(int ScannedFiles, int DeletedFiles, int FailedDeletes);

/// <summary>
/// Secure local filesystem storage. Keys are server-generated, paths are canonicalized
/// under one root, and links/reparse points are rejected before every operation.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    public const string ProviderNameValue = "local";
    private const int BufferSize = 81920;

    private static readonly Regex StorageKeyPattern = new(
        "^assets/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\\.[a-z0-9]{1,10}$",
        RegexOptions.CultureInvariant);

    private static readonly Regex ExtensionPattern = new(
        "^\\.[a-z0-9]{1,10}$",
        RegexOptions.CultureInvariant);

    private static readonly IReadOnlyDictionary<string, string> ContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".csv"] = "text/csv; charset=utf-8",
            [".tsv"] = "text/tab-separated-values; charset=utf-8",
            [".json"] = "application/json",
            [".jsonl"] = "application/x-ndjson",
            [".txt"] = "text/plain; charset=utf-8",
            [".md"] = "text/markdown; charset=utf-8",
            [".zip"] = "application/zip"
        };

    private readonly string _rootPath;
    private readonly StorageOptions _options;
    private readonly IDateTimeProvider _clock;
    private readonly ILogger<LocalFileStorage> _logger;
    private readonly ZabanLabDbContext? _dbContext;
    private readonly IReadOnlySet<string> _allowedExtensions;

    public LocalFileStorage(
        IOptions<StorageOptions> options,
        IDateTimeProvider clock,
        IHostEnvironment environment,
        ILogger<LocalFileStorage> logger,
        ZabanLabDbContext? dbContext = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options.Value;
        _clock = clock;
        _logger = logger;
        _dbContext = dbContext;

        var errors = StorageOptionsValidation.Validate(_options, environment);

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        _rootPath = StorageOptionsValidation.ResolveRoot(_options, environment);
        _allowedExtensions = new HashSet<string>(
            StorageOptionsValidation.NormalizeAllowedExtensions(_options.AllowedExtensions),
            StringComparer.OrdinalIgnoreCase);
    }

    public string ProviderName => ProviderNameValue;

    public async Task<StoredFile> SaveAsync(
        Stream content,
        FileStorageWriteOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(options);

        if (!content.CanRead)
        {
            throw new ArgumentException("The upload stream must be readable.", nameof(content));
        }

        var extension = NormalizeExtension(options.Extension);

        if (!_allowedExtensions.Contains(extension))
        {
            throw new InvalidOperationException("The file extension is not allowed by storage configuration.");
        }

        ValidateContentType(options.ContentType);

        if (options.MaxBytes <= 0)
        {
            throw new ArgumentException("A maximum byte count must be greater than zero.", nameof(options));
        }

        var maxBytes = Math.Min(options.MaxBytes, _options.MaxFileSizeBytes);
        var now = _clock.UtcNow.ToUniversalTime();
        var year = now.UtcDateTime.ToString("yyyy", CultureInfo.InvariantCulture);
        var month = now.UtcDateTime.ToString("MM", CultureInfo.InvariantCulture);
        var storageKey = $"assets/{year}/{month}/{Guid.NewGuid():N}{extension}";
        var finalPath = ResolveSafePath(storageKey);
        var assetsDirectory = Path.Combine(_rootPath, "assets");
        var yearDirectory = Path.Combine(assetsDirectory, year);
        var monthDirectory = Path.Combine(yearDirectory, month);
        var tempDirectory = Path.Combine(_rootPath, ".tmp");
        var tempPath = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}.tmp");

        string? createdTempPath = null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        try
        {
            EnsureDirectorySafe(_rootPath);
            EnsureDirectorySafe(assetsDirectory);
            EnsureDirectorySafe(yearDirectory);
            EnsureDirectorySafe(monthDirectory);
            EnsureDirectorySafe(tempDirectory);
            EnsureNoReparsePoints(_rootPath, tempPath);

            long totalBytes = 0;

            await using (var stream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             BufferSize,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                createdTempPath = tempPath;
                var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

                try
                {
                    int read;

                    while ((read = await content.ReadAsync(
                               buffer.AsMemory(0, buffer.Length),
                               cancellationToken)) > 0)
                    {
                        totalBytes += read;

                        if (totalBytes > maxBytes)
                        {
                            throw new InvalidOperationException(
                                $"The file exceeds the configured maximum size of {maxBytes} bytes.");
                        }

                        hash.AppendData(buffer, 0, read);
                        await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }

                    if (totalBytes == 0)
                    {
                        throw new InvalidOperationException("An empty file is not allowed.");
                    }

                    await stream.FlushAsync(cancellationToken);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }

            var sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();

            EnsureNoReparsePoints(_rootPath, finalPath);

            if (TryGetAttributes(finalPath, out _))
            {
                throw new InvalidOperationException("The storage target already exists.");
            }

            File.Move(tempPath, finalPath, overwrite: false);
            createdTempPath = null;

            return new StoredFile(storageKey, ProviderName, totalBytes, sha256);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            if (createdTempPath is not null)
            {
                TryDeleteFile(createdTempPath);
            }

            throw new InvalidOperationException("The file could not be stored.");
        }
        catch
        {
            if (createdTempPath is not null)
            {
                TryDeleteFile(createdTempPath);
            }

            throw;
        }
    }

    public Task<FileStorageInfo?> GetInfoAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = ResolveSafePath(storageKey);

        if (!TryGetRegularFileLength(path, out var sizeBytes))
        {
            return Task.FromResult<FileStorageInfo?>(null);
        }

        return Task.FromResult<FileStorageInfo?>(
            new FileStorageInfo(sizeBytes, GetContentType(storageKey), null));
    }

    public Task<FileStorageContent?> OpenReadAsync(
        string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = ResolveSafePath(storageKey);

        if (!TryGetRegularFileLength(path, out var sizeBytes))
        {
            return Task.FromResult<FileStorageContent?>(null);
        }

        try
        {
            var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            try
            {
                EnsureNoReparsePoints(_rootPath, path);

                if (!TryGetRegularFileLength(path, out var currentSize) || currentSize != sizeBytes)
                {
                    throw new InvalidOperationException("The stored file changed before it could be opened.");
                }

                return Task.FromResult<FileStorageContent?>(
                    new FileStorageContent(stream, GetContentType(storageKey), sizeBytes));
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        catch (FileNotFoundException)
        {
            return Task.FromResult<FileStorageContent?>(null);
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult<FileStorageContent?>(null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InvalidOperationException("The stored file could not be opened.");
        }
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = ResolveSafePath(storageKey);

        if (!TryGetAttributes(path, out var attributes))
        {
            return Task.CompletedTask;
        }

        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new InvalidOperationException("The stored path is not a regular file.");
        }

        try
        {
            File.Delete(path);
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The stored file could not be deleted.");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Removes unreferenced asset files and abandoned temporary files older than the
    /// configured grace period. Referenced files of soft-deleted datasets stay intact.
    /// </summary>
    public async Task<OrphanCleanupResult> CleanupOrphansAsync(CancellationToken cancellationToken = default)
    {
        if (_dbContext is null)
        {
            throw new InvalidOperationException("Database reference access is required for orphan cleanup.");
        }

        if (!Directory.Exists(_rootPath))
        {
            return new OrphanCleanupResult(0, 0, 0);
        }

        var cutoffUtc = (_clock.UtcNow - TimeSpan.FromHours(_options.OrphanGraceHours)).UtcDateTime;
        var scannedFiles = 0;
        var deletedFiles = 0;
        var failedDeletes = 0;
        var candidateKeys = new List<string>();
        var tempFiles = new List<string>();

        foreach (var file in EnumerateRegularFilesSafe(Path.Combine(_rootPath, "assets")))
        {
            cancellationToken.ThrowIfCancellationRequested();
            scannedFiles++;

            var key = Path.GetRelativePath(_rootPath, file).Replace(Path.DirectorySeparatorChar, '/');

            if (!StorageKeyPattern.IsMatch(key) ||
                !IsStrictlyUnderRoot(Path.GetFullPath(file)) ||
                !IsOlderThanGrace(file, cutoffUtc))
            {
                continue;
            }

            candidateKeys.Add(key);
        }

        foreach (var file in EnumerateRegularFilesSafe(Path.Combine(_rootPath, ".tmp")))
        {
            cancellationToken.ThrowIfCancellationRequested();
            scannedFiles++;

            if (IsOlderThanGrace(file, cutoffUtc))
            {
                tempFiles.Add(file);
            }
        }

        const int referenceBatchSize = 500;

        for (var offset = 0; offset < candidateKeys.Count; offset += referenceBatchSize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var batch = candidateKeys
                .Skip(offset)
                .Take(referenceBatchSize)
                .ToArray();

            var referenced = await _dbContext.DatasetAssets
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(asset =>
                    asset.StorageProvider == ProviderName &&
                    batch.Contains(asset.StorageKey))
                .Select(asset => asset.StorageKey)
                .ToListAsync(cancellationToken);

            var unreferenced = batch
                .Except(referenced, StringComparer.Ordinal)
                .ToArray();

            if (unreferenced.Length == 0)
            {
                continue;
            }

            // Re-check immediately before deletion so a recently committed row wins.
            var stillReferenced = await _dbContext.DatasetAssets
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(asset =>
                    asset.StorageProvider == ProviderName &&
                    unreferenced.Contains(asset.StorageKey))
                .Select(asset => asset.StorageKey)
                .ToListAsync(cancellationToken);

            foreach (var key in unreferenced.Except(stillReferenced, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    await DeleteAsync(key, cancellationToken);
                    deletedFiles++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
                {
                    failedDeletes++;
                    _logger.LogWarning("Failed to delete one orphan storage object.");
                }
            }
        }

        foreach (var tempFile in tempFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (TryGetAttributes(tempFile, out var attributes) &&
                    (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0)
                {
                    File.Delete(tempFile);
                    deletedFiles++;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failedDeletes++;
                _logger.LogWarning("Failed to delete one orphan temporary storage file.");
            }
        }

        return new OrphanCleanupResult(scannedFiles, deletedFiles, failedDeletes);
    }

    private string ResolveSafePath(string storageKey)
    {
        ValidateStorageKey(storageKey);

        var relativePath = storageKey.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_rootPath, relativePath));

        if (!IsStrictlyUnderRoot(fullPath))
        {
            throw new ArgumentException("The storage key is invalid.", nameof(storageKey));
        }

        EnsureNoReparsePoints(_rootPath, fullPath);

        return fullPath;
    }

    private bool IsStrictlyUnderRoot(string fullPath)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var root = Path.TrimEndingDirectorySeparator(_rootPath);
        var prefix = root + Path.DirectorySeparatorChar;

        return fullPath.StartsWith(prefix, comparison);
    }

    private static void ValidateStorageKey(string? storageKey)
    {
        if (string.IsNullOrEmpty(storageKey) ||
            storageKey.Length > DatasetAsset.StorageKeyMaxLength ||
            storageKey.IndexOf('\0') >= 0 ||
            storageKey.IndexOf('\\') >= 0 ||
            Path.IsPathRooted(storageKey) ||
            storageKey.Contains("..", StringComparison.Ordinal) ||
            !StorageKeyPattern.IsMatch(storageKey))
        {
            throw new ArgumentException("The storage key is invalid.", nameof(storageKey));
        }
    }

    private static string NormalizeExtension(string? extension)
    {
        var normalized = extension?.Trim().ToLowerInvariant() ?? string.Empty;

        if (!ExtensionPattern.IsMatch(normalized))
        {
            throw new ArgumentException("The file extension is invalid.", nameof(extension));
        }

        return normalized;
    }

    private static void ValidateContentType(string? contentType)
    {
        var trimmed = contentType?.Trim() ?? string.Empty;

        if (trimmed.Length == 0 ||
            trimmed.Length > DatasetAsset.ContentTypeMaxLength ||
            trimmed.Any(char.IsControl))
        {
            throw new ArgumentException("The content type is invalid.", nameof(contentType));
        }
    }

    private static string GetContentType(string storageKey)
    {
        var dotIndex = storageKey.LastIndexOf('.');
        var extension = dotIndex >= 0 ? storageKey[dotIndex..] : string.Empty;

        return ContentTypes.TryGetValue(extension, out var contentType)
            ? contentType
            : "application/octet-stream";
    }

    private static bool IsOlderThanGrace(string path, DateTime cutoffUtc)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path) <= cutoffUtc;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void EnsureDirectorySafe(string directoryPath)
    {
        var fullPath = Path.GetFullPath(directoryPath);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(
                Path.TrimEndingDirectorySeparator(fullPath),
                Path.TrimEndingDirectorySeparator(_rootPath),
                comparison))
        {
            EnsureNotReparsePointAt(fullPath);

            if (TryGetAttributes(fullPath, out var rootAttributes) &&
                (rootAttributes & FileAttributes.Directory) == 0)
            {
                throw new InvalidOperationException("The storage root is not a directory.");
            }

            if (!Directory.Exists(fullPath))
            {
                Directory.CreateDirectory(fullPath);
            }

            EnsureNotReparsePointAt(fullPath);
            return;
        }

        if (!IsStrictlyUnderRoot(fullPath))
        {
            throw new InvalidOperationException("The storage path is outside the storage root.");
        }

        EnsureDirectorySafe(_rootPath);

        var relative = Path.GetRelativePath(_rootPath, fullPath);
        var current = _rootPath;

        foreach (var segment in relative.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            EnsureNotReparsePointAt(current);

            if (TryGetAttributes(current, out var attributes) &&
                (attributes & FileAttributes.Directory) == 0)
            {
                throw new InvalidOperationException("A storage path component is not a directory.");
            }

            if (!Directory.Exists(current))
            {
                Directory.CreateDirectory(current);
            }

            EnsureNotReparsePointAt(current);
        }
    }

    private void EnsureNoReparsePoints(string root, string fullPath)
    {
        var normalizedRoot = Path.GetFullPath(root);
        var normalizedPath = Path.GetFullPath(fullPath);

        EnsureNotReparsePointAt(normalizedRoot);

        var relative = Path.GetRelativePath(normalizedRoot, normalizedPath);

        if (relative == ".")
        {
            return;
        }

        var current = normalizedRoot;

        foreach (var segment in relative.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);

            if (!TryGetAttributes(current, out _))
            {
                return;
            }

            EnsureNotReparsePointAt(current);
        }
    }

    private static void EnsureNotReparsePointAt(string path)
    {
        if (!TryGetAttributes(path, out var attributes))
        {
            return;
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("The storage path contains a symbolic link or reparse point.");
        }

        try
        {
            var linkTarget = (attributes & FileAttributes.Directory) != 0
                ? new DirectoryInfo(path).LinkTarget
                : new FileInfo(path).LinkTarget;

            if (linkTarget is not null)
            {
                throw new InvalidOperationException("The storage path contains a symbolic link or reparse point.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The storage path could not be inspected.");
        }
    }

    private static bool TryGetRegularFileLength(string path, out long sizeBytes)
    {
        sizeBytes = 0;

        if (!TryGetAttributes(path, out var attributes))
        {
            return false;
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("The stored path contains a symbolic link or reparse point.");
        }

        if ((attributes & FileAttributes.Directory) != 0)
        {
            throw new InvalidOperationException("The stored path is not a regular file.");
        }

        try
        {
            var info = new FileInfo(path);

            if (!info.Exists)
            {
                return false;
            }

            sizeBytes = info.Length;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The stored file could not be inspected.");
        }
    }

    private static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            attributes = default;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            attributes = default;
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The storage path could not be inspected.");
        }
    }

    private List<string> EnumerateRegularFilesSafe(string directory)
    {
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(directory);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            try
            {
                if (!TryGetAttributes(current, out var directoryAttributes) ||
                    (directoryAttributes & FileAttributes.ReparsePoint) != 0 ||
                    (directoryAttributes & FileAttributes.Directory) == 0)
                {
                    continue;
                }

                foreach (var entry in Directory.EnumerateFileSystemEntries(current))
                {
                    try
                    {
                        if (!TryGetAttributes(entry, out var attributes) ||
                            (attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            continue;
                        }

                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            pending.Push(entry);
                        }
                        else
                        {
                            files.Add(entry);
                        }
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        _logger.LogWarning("Skipped one storage entry during orphan scan.");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _logger.LogWarning("Skipped one storage directory during orphan scan.");
            }
        }

        return files;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (TryGetAttributes(path, out var attributes) &&
                (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0)
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of a temporary file.
        }
    }
}
