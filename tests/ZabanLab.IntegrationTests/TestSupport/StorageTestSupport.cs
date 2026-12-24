using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Infrastructure.Persistence;
using ZabanLab.Infrastructure.Storage;

namespace ZabanLab.IntegrationTests.TestSupport;

internal sealed class TestClock : IDateTimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
}

internal sealed class TestHostEnvironment : IHostEnvironment
{
    public string EnvironmentName { get; set; } = "Testing";

    public string ApplicationName { get; set; } = "ZabanLab.Tests";

    public string ContentRootPath { get; set; } = string.Empty;

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

internal sealed class TestCurrentUser : ICurrentUser
{
    private readonly HashSet<string> _roles;

    public TestCurrentUser(Guid userId, params string[] roles)
    {
        UserId = userId;
        _roles = new HashSet<string>(roles, StringComparer.OrdinalIgnoreCase);
    }

    public Guid? UserId { get; }

    public string? UserName => "test-user";

    public string? Email => "test-user@example.org";

    public bool IsAuthenticated => true;

    public string? IpAddress => null;

    public bool IsInRole(string role) => _roles.Contains(role);
}

internal sealed class StorageTestWorkspace : IDisposable
{
    public StorageTestWorkspace()
    {
        BaseDirectory = Path.Combine(Path.GetTempPath(), $"zabanlab-storage-{Guid.NewGuid():N}");
        StorageRoot = Path.Combine(BaseDirectory, "storage");
        Directory.CreateDirectory(Path.Combine(BaseDirectory, "wwwroot"));
        Environment = new TestHostEnvironment { ContentRootPath = BaseDirectory };
    }

    public string BaseDirectory { get; }

    public string StorageRoot { get; }

    public TestHostEnvironment Environment { get; }

    public StorageOptions CreateOptions(
        long maxFileSizeBytes = 1024,
        double orphanGraceHours = 1,
        string[]? allowedExtensions = null) =>
        new()
        {
            Provider = LocalFileStorage.ProviderNameValue,
            LocalRoot = StorageRoot,
            MaxFileSizeBytes = maxFileSizeBytes,
            AllowedExtensions = allowedExtensions ??
                                DatasetAssetUploadOptions.DefaultAllowedExtensions.ToArray(),
            OrphanGraceHours = orphanGraceHours
        };

    public LocalFileStorage CreateStorage(
        StorageOptions options,
        IDateTimeProvider clock,
        ZabanLabDbContext? dbContext = null) =>
        new(
            Options.Create(options),
            clock,
            Environment,
            NullLogger<LocalFileStorage>.Instance,
            dbContext);

    public string GetPhysicalPath(string storageKey) =>
        Path.Combine(StorageRoot, storageKey.Replace('/', Path.DirectorySeparatorChar));

    public void Dispose()
    {
        RemoveDirectoryTree(BaseDirectory);
    }

    private static void RemoveDirectoryTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            var attributes = File.GetAttributes(entry);

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    Directory.Delete(entry);
                }
                else
                {
                    File.Delete(entry);
                }
            }
            else if ((attributes & FileAttributes.Directory) != 0)
            {
                RemoveDirectoryTree(entry);
            }
            else
            {
                File.Delete(entry);
            }
        }

        Directory.Delete(path);
    }
}
