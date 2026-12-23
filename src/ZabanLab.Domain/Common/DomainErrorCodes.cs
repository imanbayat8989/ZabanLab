namespace ZabanLab.Domain.Common;

/// <summary>
/// Error codes that domain exceptions carry. The Domain project has no dependencies,
/// so it owns these constants. The API maps them to HTTP status codes.
/// </summary>
public static class DomainErrorCodes
{
    public const string Validation = "validation.failed";
    public const string RuleViolated = "domain.rule_violated";
}
