using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ZabanLab.Infrastructure.Persistence;

namespace ZabanLab.IntegrationTests;

/// <summary>
/// Hosts the real API pipeline with an in-memory database, so no PostgreSQL server is needed.
/// </summary>
public sealed class ZabanLabApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The API reads its settings while the host is built, before this factory can add
        // configuration providers. appsettings.Testing.json therefore holds the test values.
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            // Remove the PostgreSQL registration completely, including the options builder
            // that EF Core stores as a separate service.
            services.RemoveAll<DbContextOptions<ZabanLabDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ZabanLabDbContext>>();
            services.RemoveAll<ZabanLabDbContext>();

            services.AddDbContext<ZabanLabDbContext>(options =>
                options.UseInMemoryDatabase($"zabanlab-integration-{Guid.NewGuid():N}"));
        });
    }
}
