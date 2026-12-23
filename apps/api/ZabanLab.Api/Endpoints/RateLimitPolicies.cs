namespace ZabanLab.Api.Endpoints;

/// <summary>
/// Named rate-limit policies. The global policy protects the whole API; the authentication
/// policy is stricter, because password guesses are cheap for an attacker.
/// </summary>
public static class RateLimitPolicies
{
    public const string Authentication = "auth";
}
