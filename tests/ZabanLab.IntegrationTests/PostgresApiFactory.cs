using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Identity;
using ZabanLab.Infrastructure.Persistence;

namespace ZabanLab.IntegrationTests;

/// <summary>
/// Hosts the real API pipeline on a real PostgreSQL database, so relational behaviour
/// (transactions, unique indexes, compare-and-set rotation) is tested for real.
/// The database is a dedicated test database, never the development or production one.
/// </summary>
public class PostgresApiFactory : WebApplicationFactory<Program>
{
    private static readonly object InitializationLock = new();
    private static bool _initialized;

    public PostgresApiFactory()
    {
        EnsureDatabaseIsReady();
    }

    /// <summary>
    /// Test connection string. Resolution order: <c>ZABANLAB_TEST_POSTGRES</c>, user secret
    /// <c>ConnectionStrings:Tests</c>, user secret <c>ConnectionStrings:Default</c>.
    /// </summary>
    public static string ConnectionString { get; } = ResolveConnectionString();

    private static string StorageRootPath { get; } =
        Path.Combine(Path.GetTempPath(), $"zabanlab-api-storage-{Guid.NewGuid():N}");

    static PostgresApiFactory()
    {
        // The API reads its connection string while the host is built. Setting the standard
        // environment variable keeps the real registration, its retry policy and its model,
        // instead of replacing the DbContext with a simplified test registration.
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", ConnectionString);
        Environment.SetEnvironmentVariable("Storage__LocalRoot", StorageRootPath);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && GetType() == typeof(PostgresApiFactory) && Directory.Exists(StorageRootPath))
        {
            try
            {
                Directory.Delete(StorageRootPath, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
    }

    private void EnsureDatabaseIsReady()
    {
        lock (InitializationLock)
        {
            if (_initialized)
            {
                return;
            }

            using var scope = Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();

            try
            {
                dbContext.Database.Migrate();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InvalidCatalogName)
            {
                throw new InvalidOperationException(
                    $"The test database does not exist. Create it once: {CreateDatabaseSql}", exception);
            }

            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

            foreach (var roleName in RoleNames.All)
            {
                if (!roleManager.RoleExistsAsync(roleName).GetAwaiter().GetResult())
                {
                    roleManager.CreateAsync(new ApplicationRole(roleName)).GetAwaiter().GetResult();
                }
            }

            _initialized = true;
        }
    }

    public const string CreateDatabaseSql =
        "CREATE DATABASE zabanlab_tests OWNER zabanlab;";

    private static string ResolveConnectionString()
    {
        var explicitValue = Environment.GetEnvironmentVariable("ZABANLAB_TEST_POSTGRES");

        if (!string.IsNullOrWhiteSpace(explicitValue))
        {
            return explicitValue;
        }

        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(typeof(Program).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();

        return configuration.GetConnectionString("Tests")
               ?? configuration.GetConnectionString("Default")
               ?? throw new InvalidOperationException(
                   "No test connection string. Set ZABANLAB_TEST_POSTGRES, or the user secret " +
                   "ConnectionStrings:Tests, for example: " +
                   "Host=localhost;Port=5432;Database=zabanlab_tests;Username=zabanlab;Password=...");
    }
}

/// <summary>
/// All PostgreSQL tests share one database and one host, so they run one after another.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresApiFactory>
{
    public const string Name = "postgres";
}
