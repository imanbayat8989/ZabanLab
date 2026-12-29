using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.Contracts;

/// <summary>
/// Canonical JSON serialization shared by configuration snapshots, output summaries and DTO mapping.
/// </summary>
public static class AnalysisJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, Options);

    public static T? Deserialize<T>(string? json)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Resolved configuration snapshot stored with an analysis run, plus its canonical hash.
/// </summary>
public sealed record AnalysisConfigurationSnapshot(
    string Json,
    string Hash,
    PersianNlpOptions Normalization);

internal sealed record AnalysisConfigurationPayload(
    int ContractVersion,
    PersianNlpOptions Normalization);

/// <summary>
/// Builds the deterministic configuration snapshot and validates stored snapshots when the worker reads them.
/// </summary>
public static class AnalysisConfiguration
{
    public const int ContractVersion = 1;

    private static readonly string[] RootProperties =
    [
        "contractVersion",
        "normalization"
    ];

    private static readonly string[] NormalizationProperties =
    [
        "whitespaceMode",
        "digitPolicy",
        "removeDiacritics",
        "removeTatweel",
        "removePunctuation",
        "removeStopWords",
        "lowercaseEnglish"
    ];

    public static AnalysisConfigurationSnapshot Create(PersianNlpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var resolved = new PersianNlpOptions
        {
            WhitespaceMode = options.WhitespaceMode,
            DigitPolicy = options.DigitPolicy,
            RemoveDiacritics = options.RemoveDiacritics,
            RemoveTatweel = options.RemoveTatweel,
            RemovePunctuation = options.RemovePunctuation,
            RemoveStopWords = options.RemoveStopWords,
            LowercaseEnglish = options.LowercaseEnglish
        };

        var json = AnalysisJson.Serialize(
            new AnalysisConfigurationPayload(ContractVersion, resolved));
        var hash = ComputeHash(json);

        return new AnalysisConfigurationSnapshot(json, hash, resolved);
    }

    /// <summary>
    /// Strictly parses and validates a stored snapshot. The snapshot must contain exactly
    /// <c>contractVersion</c> and <c>normalization</c>, with exactly the seven supported
    /// normalization fields of the correct JSON types and values. When
    /// <paramref name="expectedHash"/> is supplied, the canonical hash must match it.
    /// </summary>
    public static PersianNlpOptions? TryReadNormalization(
        string? configurationSnapshot,
        string? expectedHash = null)
    {
        if (string.IsNullOrWhiteSpace(configurationSnapshot))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(configurationSnapshot);
            var root = document.RootElement;

            if (!TryReadExactObject(root, RootProperties, out var rootValues))
            {
                return null;
            }

            if (rootValues["contractVersion"].ValueKind != JsonValueKind.Number ||
                !rootValues["contractVersion"].TryGetInt32(out var contractVersion) ||
                contractVersion != ContractVersion)
            {
                return null;
            }

            if (!TryReadExactObject(
                    rootValues["normalization"],
                    NormalizationProperties,
                    out var normalizationValues))
            {
                return null;
            }

            if (!TryReadString(normalizationValues["whitespaceMode"], out var whitespaceMode) ||
                whitespaceMode is not ("collapse" or "preserve"))
            {
                return null;
            }

            if (!TryReadString(normalizationValues["digitPolicy"], out var digitPolicy) ||
                digitPolicy is not ("preserve" or "latin" or "persian" or "arabic"))
            {
                return null;
            }

            if (!TryReadBoolean(normalizationValues["removeDiacritics"], out var removeDiacritics) ||
                !TryReadBoolean(normalizationValues["removeTatweel"], out var removeTatweel) ||
                !TryReadBoolean(normalizationValues["removePunctuation"], out var removePunctuation) ||
                !TryReadBoolean(normalizationValues["removeStopWords"], out var removeStopWords) ||
                !TryReadBoolean(normalizationValues["lowercaseEnglish"], out var lowercaseEnglish))
            {
                return null;
            }

            var options = new PersianNlpOptions
            {
                WhitespaceMode = whitespaceMode,
                DigitPolicy = digitPolicy,
                RemoveDiacritics = removeDiacritics,
                RemoveTatweel = removeTatweel,
                RemovePunctuation = removePunctuation,
                RemoveStopWords = removeStopWords,
                LowercaseEnglish = lowercaseEnglish
            };

            var canonical = Create(options);

            if (!string.IsNullOrWhiteSpace(expectedHash) &&
                !string.Equals(canonical.Hash, expectedHash.Trim(), StringComparison.Ordinal))
            {
                return null;
            }

            return canonical.Normalization;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string ComputeHash(string canonicalJson)
    {
        var bytes = Encoding.UTF8.GetBytes(canonicalJson);
        var hash = SHA256.HashData(bytes);

        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool TryReadExactObject(
        JsonElement element,
        string[] expectedProperties,
        out Dictionary<string, JsonElement> values)
    {
        values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (!values.TryAdd(property.Name, property.Value))
            {
                return false;
            }
        }

        if (values.Count != expectedProperties.Length)
        {
            return false;
        }

        foreach (var expected in expectedProperties)
        {
            if (!values.ContainsKey(expected))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReadString(JsonElement element, out string value)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            value = element.GetString() ?? string.Empty;
            return value.Length > 0;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryReadBoolean(JsonElement element, out bool value)
    {
        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = element.GetBoolean();
            return true;
        }

        value = false;
        return false;
    }
}
