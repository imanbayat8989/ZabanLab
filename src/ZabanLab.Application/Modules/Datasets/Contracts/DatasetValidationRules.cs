using System.Text.RegularExpressions;

namespace ZabanLab.Application.Modules.Datasets.Contracts;

internal static class DatasetValidationRules
{
    private static readonly Regex LanguageCodePattern = new(
        "^[a-z]{2,3}(-[a-z0-9]{2,8})*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsValidOptionalLanguageCode(string? value) =>
        string.IsNullOrWhiteSpace(value) || LanguageCodePattern.IsMatch(value.Trim());

    public static bool IsValidOptionalHttpUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        return Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}
