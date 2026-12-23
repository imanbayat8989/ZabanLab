namespace ZabanLab.Api.Configuration;

/// <summary>
/// API versions exposed over the URL segment, for example /api/v1.
/// Add a version here and in the version set in Program.cs.
/// </summary>
public static class ApiVersions
{
    public const string Current = "v1";

    public static readonly string[] All = [Current];
}
