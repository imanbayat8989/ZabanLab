namespace ZabanLab.Infrastructure.Options;

/// <summary>
/// Database behaviour that is safe to change per environment.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>
    /// Apply EF Core migrations when the host starts. Turn on for containers, off for production
    /// when a release pipeline runs migrations.
    /// </summary>
    public bool MigrateOnStartup { get; set; }

    public bool SeedRolesOnStartup { get; set; } = true;

    public int CommandTimeoutSeconds { get; set; } = 30;
}
