using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ZabanLab.Application.Modules.Datasets.Contracts;

namespace ZabanLab.Infrastructure.Storage;

internal static class StorageOptionsValidation
{
    private static readonly HashSet<string> DefaultExtensions =
        new(DatasetAssetUploadOptions.DefaultAllowedExtensions, StringComparer.OrdinalIgnoreCase);

    private static readonly Regex ExtensionPattern = new(
        "^\\.[a-z0-9]{1,10}$",
        RegexOptions.CultureInvariant);

    public static string[] NormalizeAllowedExtensions(IEnumerable<string>? configured)
    {
        var normalized = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in configured ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            foreach (var part in entry.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries))
            {
                var extension = part.Trim().ToLowerInvariant();

                if (extension.Length > 0 && seen.Add(extension))
                {
                    normalized.Add(extension);
                }
            }
        }

        return normalized.ToArray();
    }

    public static IReadOnlyList<string> Validate(StorageOptions options, IHostEnvironment environment)
    {
        var errors = new List<string>();

        if (!string.Equals(options.Provider?.Trim(), LocalFileStorage.ProviderNameValue, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Storage:Provider must be 'local' in Phase 4.");
        }

        if (options.MaxFileSizeBytes <= 0)
        {
            errors.Add("Storage:MaxFileSizeBytes must be greater than zero.");
        }

        if (double.IsNaN(options.OrphanGraceHours) ||
            double.IsInfinity(options.OrphanGraceHours) ||
            options.OrphanGraceHours < 0)
        {
            errors.Add("Storage:OrphanGraceHours must be a finite value of zero or more.");
        }

        var normalizedExtensions = new List<string>();

        foreach (var entry in options.AllowedExtensions ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                errors.Add("Storage:AllowedExtensions cannot contain an empty extension.");
                continue;
            }

            foreach (var part in entry.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries))
            {
                var extension = part.Trim().ToLowerInvariant();

                if (!ExtensionPattern.IsMatch(extension))
                {
                    errors.Add("Storage:AllowedExtensions contains an invalid extension.");
                    continue;
                }

                if (!DefaultExtensions.Contains(extension))
                {
                    errors.Add("Storage:AllowedExtensions can only narrow the approved default extension set.");
                    continue;
                }

                if (!normalizedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                {
                    normalizedExtensions.Add(extension);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(options.LocalRoot))
        {
            errors.Add("Storage:LocalRoot is required.");
        }
        else
        {
            if (!TryResolveRoot(options.LocalRoot, environment, out _, out var rootError))
            {
                errors.Add(rootError!);
            }
        }

        return errors;
    }

    public static string ResolveRoot(StorageOptions options, IHostEnvironment environment)
    {
        if (!TryResolveRoot(options.LocalRoot, environment, out var root, out var error))
        {
            throw new InvalidOperationException(error);
        }

        return root!;
    }

    private static bool TryResolveRoot(
        string? localRoot,
        IHostEnvironment environment,
        out string? resolvedRoot,
        out string? error)
    {
        resolvedRoot = null;
        error = null;

        if (string.IsNullOrWhiteSpace(localRoot))
        {
            error = "Storage:LocalRoot is required.";
            return false;
        }

        try
        {
            var contentRoot = Path.GetFullPath(environment.ContentRootPath);
            var fullRoot = Path.GetFullPath(
                Path.IsPathRooted(localRoot)
                    ? localRoot
                    : Path.Combine(contentRoot, localRoot));
            fullRoot = Path.TrimEndingDirectorySeparator(fullRoot);

            var candidateWebRoot = environment is IWebHostEnvironment webHostEnvironment &&
                                   !string.IsNullOrWhiteSpace(webHostEnvironment.WebRootPath)
                ? Path.GetFullPath(webHostEnvironment.WebRootPath)
                : Path.GetFullPath(Path.Combine(contentRoot, "wwwroot"));
            candidateWebRoot = Path.TrimEndingDirectorySeparator(candidateWebRoot);

            if (IsSameOrDescendant(fullRoot, candidateWebRoot))
            {
                error = "Storage:LocalRoot must be outside the web root.";
                return false;
            }

            resolvedRoot = fullRoot;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Storage:LocalRoot is not a valid local path.";
            return false;
        }
    }

    internal static bool IsSameOrDescendant(string path, string ancestor)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var normalizedAncestor = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ancestor));

        if (string.Equals(normalizedPath, normalizedAncestor, comparison))
        {
            return true;
        }

        var separator = Path.DirectorySeparatorChar;
        var altSeparator = Path.AltDirectorySeparatorChar;

        return normalizedPath.StartsWith(normalizedAncestor + separator, comparison) ||
               (altSeparator != separator &&
                normalizedPath.StartsWith(normalizedAncestor + altSeparator, comparison));
    }

}

public sealed class StorageOptionsValidator : IValidateOptions<StorageOptions>
{
    private readonly IHostEnvironment _environment;

    public StorageOptionsValidator(IHostEnvironment environment)
    {
        _environment = environment;
    }

    public ValidateOptionsResult Validate(string? name, StorageOptions options)
    {
        if (options is null)
        {
            return ValidateOptionsResult.Fail("Storage options are required.");
        }

        var errors = StorageOptionsValidation.Validate(options, _environment);

        if (errors.Count > 0)
        {
            return ValidateOptionsResult.Fail(errors);
        }

        options.AllowedExtensions = StorageOptionsValidation.NormalizeAllowedExtensions(options.AllowedExtensions);

        return ValidateOptionsResult.Success;
    }
}
