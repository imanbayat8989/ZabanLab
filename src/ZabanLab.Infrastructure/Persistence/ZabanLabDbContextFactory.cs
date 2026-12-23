using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ZabanLab.Infrastructure.Persistence;

/// <summary>
/// Used by the EF Core tools at design time to create migrations without starting the API.
/// The value is only a fallback; real environments set ConnectionStrings__Default.
/// </summary>
public sealed class ZabanLabDbContextFactory : IDesignTimeDbContextFactory<ZabanLabDbContext>
{
    public ZabanLabDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=zabanlab;Username=postgres;Password=postgres";

        var options = new DbContextOptionsBuilder<ZabanLabDbContext>()
            .UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsAssembly(typeof(ZabanLabDbContext).Assembly.FullName))
            .Options;

        return new ZabanLabDbContext(options);
    }
}
