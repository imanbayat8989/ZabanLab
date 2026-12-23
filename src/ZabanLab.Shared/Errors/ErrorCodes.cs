namespace ZabanLab.Shared.Errors;

/// <summary>
/// Error codes used by the API contracts. Keep them stable: clients depend on them.
/// </summary>
public static class ErrorCodes
{
    public const string Validation = "validation.failed";
    public const string NotFound = "resource.not_found";
    public const string Conflict = "resource.conflict";
    public const string Unauthorized = "auth.unauthorized";
    public const string Forbidden = "auth.forbidden";
    public const string Unavailable = "service.unavailable";
    public const string Unexpected = "server.unexpected_error";
    public const string DomainRuleViolated = "domain.rule_violated";
    public const string ExternalServiceFailure = "external_service.failed";
}
