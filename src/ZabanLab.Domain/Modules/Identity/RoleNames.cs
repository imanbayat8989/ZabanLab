namespace ZabanLab.Domain.Modules.Identity;

/// <summary>
/// Role names used by the platform. They are seeded at startup; no user is seeded.
/// </summary>
public static class RoleNames
{
    public const string Administrator = "Administrator";
    public const string Researcher = "Researcher";
    public const string Reviewer = "Reviewer";

    public static readonly string[] All = [Administrator, Researcher, Reviewer];
}
