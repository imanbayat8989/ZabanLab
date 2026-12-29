using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Infrastructure.Storage;
using ZabanLab.IntegrationTests.TestSupport;

namespace ZabanLab.IntegrationTests.Storage;

public sealed class LocalFileStorageTests
{
    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public async Task SaveReadInfoAndDelete_RoundTripBytesWithStreamingSha256()
    {
        using var workspace = new StorageTestWorkspace();
        var clock = new TestClock();
        var storage = workspace.CreateStorage(workspace.CreateOptions(maxFileSizeBytes: 1024), clock);
        var bytes = Encoding.UTF8.GetBytes("id,text\n1,سلام دنیا\n");

        var stored = await storage.SaveAsync(
            new MemoryStream(bytes),
            new FileStorageWriteOptions(".CSV", "application/octet-stream", 1024));

        Assert.Matches(@"^assets/2026/12/[0-9a-f]{32}\.csv$", stored.StorageKey);
        Assert.Equal("local", stored.ProviderName);
        Assert.Equal(bytes.Length, stored.SizeBytes);
        Assert.Equal(Sha256Hex(bytes), stored.Sha256Hash);
        Assert.True(File.Exists(workspace.GetPhysicalPath(stored.StorageKey)));

        var info = await storage.GetInfoAsync(stored.StorageKey);
        Assert.NotNull(info);
        Assert.Equal(bytes.Length, info.SizeBytes);
        Assert.Equal("text/csv; charset=utf-8", info.ContentType);
        Assert.Null(info.Sha256Hash);

        var content = await storage.OpenReadAsync(stored.StorageKey);
        Assert.NotNull(content);
        await using (content.Content)
        {
            using var copy = new MemoryStream();
            await content.Content.CopyToAsync(copy);
            Assert.Equal(bytes, copy.ToArray());
        }

        Assert.Equal("text/csv; charset=utf-8", content.ContentType);
        Assert.Equal(bytes.Length, content.SizeBytes);

        await storage.DeleteAsync(stored.StorageKey);
        await storage.DeleteAsync(stored.StorageKey);

        Assert.Null(await storage.GetInfoAsync(stored.StorageKey));
        Assert.Null(await storage.OpenReadAsync(stored.StorageKey));
        Assert.False(File.Exists(workspace.GetPhysicalPath(stored.StorageKey)));

        var tempDirectory = Path.Combine(workspace.StorageRoot, ".tmp");
        if (Directory.Exists(tempDirectory))
        {
            Assert.Empty(Directory.GetFiles(tempDirectory));
        }
    }

    [Fact]
    public async Task Save_EnforcesActualStreamedByteLimitAndRemovesAbandonedTempFile()
    {
        using var workspace = new StorageTestWorkspace();
        var storage = workspace.CreateStorage(workspace.CreateOptions(maxFileSizeBytes: 5), new TestClock());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            storage.SaveAsync(
                new MemoryStream(Encoding.UTF8.GetBytes("123456")),
                new FileStorageWriteOptions(".csv", "text/csv; charset=utf-8", 5)));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            storage.SaveAsync(
                new MemoryStream(),
                new FileStorageWriteOptions(".csv", "text/csv; charset=utf-8", 5)));

        var assetsDirectory = Path.Combine(workspace.StorageRoot, "assets");

        if (Directory.Exists(assetsDirectory))
        {
            Assert.Empty(Directory.GetFiles(assetsDirectory, "*", SearchOption.AllDirectories));
        }

        var tempDirectory = Path.Combine(workspace.StorageRoot, ".tmp");

        if (Directory.Exists(tempDirectory))
        {
            Assert.Empty(Directory.GetFiles(tempDirectory));
        }
    }

    [Fact]
    public async Task Save_RejectsDisallowedExtensionContentTypeAndInvalidStream()
    {
        using var workspace = new StorageTestWorkspace();
        var storage = workspace.CreateStorage(
            workspace.CreateOptions(allowedExtensions: [".csv"]),
            new TestClock());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            storage.SaveAsync(
                new MemoryStream(Encoding.UTF8.GetBytes("{}")),
                new FileStorageWriteOptions(".json", "application/json", 1024)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SaveAsync(
                new MemoryStream(Encoding.UTF8.GetBytes("data")),
                new FileStorageWriteOptions(".csv", "text/csv\r\nX-Injected: 1", 1024)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SaveAsync(
                new MemoryStream(Encoding.UTF8.GetBytes("data")),
                new FileStorageWriteOptions(".csv", "text/csv; charset=utf-8", 0)));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            storage.SaveAsync(
                new UnreadableStream(),
                new FileStorageWriteOptions(".csv", "text/csv; charset=utf-8", 1024)));
    }

    [Fact]
    public async Task InvalidStorageKeysAndTraversalAttempts_AreRejectedByEveryOperation()
    {
        using var workspace = new StorageTestWorkspace();
        var storage = workspace.CreateStorage(workspace.CreateOptions(), new TestClock());
        var guid = Guid.NewGuid().ToString("N");
        var badKeys = new[]
        {
            string.Empty,
            "../secret.csv",
            "assets/../secret.csv",
            "assets/2026/12/../../secret.csv",
            "assets\\2026\\12\\file.csv",
            "/etc/passwd",
            "C:\\temp\\file.csv",
            $"assets/2026/12/{guid.ToUpperInvariant()}.csv",
            "assets/2026/12/not-a-guid.csv",
            $"assets/2026/12/{guid}.csv.exe",
            $"assets/2026/12/{guid}.csv\0",
            $"assets/2026/12/{guid}.csv/../../escape"
        };

        foreach (var key in badKeys)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => storage.GetInfoAsync(key));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.OpenReadAsync(key));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.DeleteAsync(key));
        }

        var directoryKey = $"assets/2026/12/{guid}.csv";
        var directoryPath = workspace.GetPhysicalPath(directoryKey);
        Directory.CreateDirectory(directoryPath);

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.GetInfoAsync(directoryKey));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.OpenReadAsync(directoryKey));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.DeleteAsync(directoryKey));
        Assert.True(Directory.Exists(directoryPath));
    }

    [Fact]
    public async Task ReparsePointUnderStorageRoot_IsRejectedAndTargetIsNotDeleted()
    {
        using var workspace = new StorageTestWorkspace();
        var storage = workspace.CreateStorage(workspace.CreateOptions(), new TestClock());
        var key = $"assets/2026/12/{Guid.NewGuid():N}.csv";
        var externalDirectory = Path.Combine(workspace.BaseDirectory, "external");
        var externalMonth = Path.Combine(externalDirectory, "12");
        Directory.CreateDirectory(externalMonth);
        var externalFile = Path.Combine(externalMonth, Path.GetFileName(key.Replace('/', Path.DirectorySeparatorChar)));
        await File.WriteAllTextAsync(externalFile, "outside storage root");

        var assetsDirectory = Path.Combine(workspace.StorageRoot, "assets");
        Directory.CreateDirectory(assetsDirectory);
        var linkPath = Path.Combine(assetsDirectory, "2026");
        CreateDirectoryLink(linkPath, externalDirectory);
        Assert.True(Directory.Exists(linkPath));

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.GetInfoAsync(key));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.DeleteAsync(key));
        Assert.True(File.Exists(externalFile));
        Assert.Equal("outside storage root", await File.ReadAllTextAsync(externalFile));
    }

    [Fact]
    public void StorageOptionsValidator_AcceptsValidConfigurationAndRejectsUnsafeValues()
    {
        using var workspace = new StorageTestWorkspace();
        var validator = new StorageOptionsValidator(workspace.Environment);

        var valid = workspace.CreateOptions(allowedExtensions: [".CSV", " .json;.txt "]);
        var validResult = validator.Validate(null, valid);
        Assert.True(validResult.Succeeded);
        Assert.Equal(new[] { ".csv", ".json", ".txt" }, valid.AllowedExtensions);

        var invalidOptions = new[]
        {
            new StorageOptions
            {
                Provider = "s3",
                LocalRoot = workspace.StorageRoot,
                MaxFileSizeBytes = 1024,
                AllowedExtensions = [".csv"],
                OrphanGraceHours = 1
            },
            new StorageOptions
            {
                LocalRoot = workspace.StorageRoot,
                MaxFileSizeBytes = 0,
                AllowedExtensions = [".csv"],
                OrphanGraceHours = 1
            },
            new StorageOptions
            {
                LocalRoot = workspace.StorageRoot,
                MaxFileSizeBytes = 1024,
                AllowedExtensions = [".csv"],
                OrphanGraceHours = -1
            },
            new StorageOptions
            {
                LocalRoot = workspace.StorageRoot,
                MaxFileSizeBytes = 1024,
                AllowedExtensions = [".csv"],
                OrphanGraceHours = double.NaN
            },
            new StorageOptions
            {
                LocalRoot = workspace.StorageRoot,
                MaxFileSizeBytes = 1024,
                AllowedExtensions = [".exe"],
                OrphanGraceHours = 1
            },
            new StorageOptions
            {
                LocalRoot = workspace.StorageRoot,
                MaxFileSizeBytes = 1024,
                AllowedExtensions = [".csv", ""],
                OrphanGraceHours = 1
            },
            new StorageOptions
            {
                LocalRoot = Path.Combine(workspace.BaseDirectory, "wwwroot", "nested-storage"),
                MaxFileSizeBytes = 1024,
                AllowedExtensions = [".csv"],
                OrphanGraceHours = 1
            },
            new StorageOptions
            {
                LocalRoot = string.Empty,
                MaxFileSizeBytes = 1024,
                AllowedExtensions = [".csv"],
                OrphanGraceHours = 1
            }
        };

        foreach (var options in invalidOptions)
        {
            var result = validator.Validate(null, options);
            Assert.False(result.Succeeded);
            Assert.Throws<InvalidOperationException>(() =>
                workspace.CreateStorage(options, new TestClock()));
        }
    }

    [Fact]
    public async Task CleanupOrphans_WithoutDatabaseAccess_IsRejected()
    {
        using var workspace = new StorageTestWorkspace();
        var storage = workspace.CreateStorage(workspace.CreateOptions(), new TestClock());

        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.CleanupOrphansAsync());
    }

    private static void CreateDirectoryLink(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                ArgumentList = { "/c", "mklink", "/J", linkPath, targetPath },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            Assert.NotNull(process);
            process.WaitForExit(10_000);

            if (process.ExitCode != 0)
            {
                var error = process.StandardError.ReadToEnd();
                throw new InvalidOperationException($"Could not create a junction: {error}");
            }

            return;
        }

        Directory.CreateSymbolicLink(linkPath, targetPath);
    }

    private sealed class UnreadableStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => 0;

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
