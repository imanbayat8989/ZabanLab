using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence;

/// <summary>
/// Applies migrations and seeds roles when the host starts. It never creates a default user
/// or a default password.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(
        this IServiceProvider services,
        bool applyMigrations,
        bool seedRoles,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(DatabaseInitializer));

        if (applyMigrations)
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ZabanLabDbContext>();
            logger.LogInformation("Applying database migrations.");
            await dbContext.Database.MigrateAsync(cancellationToken);
        }

        if (!seedRoles)
        {
            return;
        }

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        foreach (var roleName in RoleNames.All)
        {
            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new ApplicationRole(roleName));

            if (result.Succeeded)
            {
                logger.LogInformation("Seeded role {Role}.", roleName);
            }
            else
            {
                logger.LogError(
                    "Could not seed role {Role}: {Errors}",
                    roleName,
                    string.Join("; ", result.Errors.Select(error => error.Description)));
            }
        }
    }
}
