using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence;

/// <summary>
/// Gives an existing account the administrator role. No account and no password is created
/// here: the first administrator registers through the normal registration endpoint and is
/// then promoted with the <c>--promote-admin</c> command of the API.
/// </summary>
public static class AdministratorBootstrapper
{
    /// <summary>
    /// Host extension used by the <c>--promote-admin</c> command of the API.
    /// </summary>
    public static Task<bool> PromoteUserToAdministratorAsync(
        this IServiceProvider services,
        string email,
        CancellationToken cancellationToken = default) =>
        PromoteAsync(services, email, cancellationToken);

    public static async Task<bool> PromoteAsync(
        IServiceProvider services,
        string email,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();

        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(AdministratorBootstrapper));

        if (string.IsNullOrWhiteSpace(email))
        {
            logger.LogError("An email address is required to promote an administrator.");
            return false;
        }

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        if (!await roleManager.RoleExistsAsync(RoleNames.Administrator))
        {
            logger.LogError(
                "The role {Role} does not exist. Start the API once with Database__SeedRolesOnStartup=true, or run the migration and role seeding.",
                RoleNames.Administrator);
            return false;
        }

        var user = await userManager.FindByEmailAsync(email.Trim());

        if (user is null)
        {
            logger.LogError(
                "No account exists with email {Email}. Register the account first, then run this command again.",
                email);
            return false;
        }

        if (await userManager.IsInRoleAsync(user, RoleNames.Administrator))
        {
            logger.LogInformation("The account {Email} is already an administrator.", email);
            return true;
        }

        var result = await userManager.AddToRoleAsync(user, RoleNames.Administrator);

        if (!result.Succeeded)
        {
            logger.LogError(
                "Could not promote {Email}: {Errors}",
                email,
                string.Join("; ", result.Errors.Select(error => error.Description)));
            return false;
        }

        logger.LogInformation("The account {Email} is now an administrator.", email);
        return true;
    }
}
