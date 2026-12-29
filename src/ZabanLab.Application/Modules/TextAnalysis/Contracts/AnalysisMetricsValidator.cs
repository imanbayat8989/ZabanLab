using System.Text;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.Application.Modules.TextAnalysis.Contracts;

/// <summary>
/// Cross-field validation of Python statistics against the returned normalized text and tokens.
/// Counting conventions intentionally match the Python pipeline:
/// character counts use Unicode code points, counts without whitespace exclude all
/// Python whitespace characters, ZWNJ is not whitespace, and digit counts use decimal digits.
/// </summary>
public static class AnalysisMetricsValidator
{
    private static readonly HashSet<string> KnownTokenTypes = new(StringComparer.Ordinal)
    {
        "word",
        "number",
        "punctuation",
        "url",
        "email",
        "mention",
        "hashtag",
        "emoji",
        "symbol"
    };

    public static bool TryValidate(PersianProcessResult? response, out string reason)
    {
        reason = string.Empty;

        if (response is null || response.Statistics is null || response.Tokens is null)
        {
            reason = "The response statistics or token list is missing.";
            return false;
        }

        var statistics = response.Statistics;
        var original = response.OriginalText;
        var normalized = response.NormalizedText;

        if (original is null || normalized is null)
        {
            reason = "The response text is missing.";
            return false;
        }

        if (!TryComputeTokenMetrics(normalized, response.Tokens, out var tokenMetrics, out reason))
        {
            return false;
        }

        var expectedRawCharacters = CodePointCount(original);
        var expectedRawCharactersWithoutWhitespace = CodePointCountWithoutWhitespace(original);

        if (statistics.RawCharacterCount != expectedRawCharacters ||
            statistics.RawCharacterCountWithoutWhitespace != expectedRawCharactersWithoutWhitespace ||
            statistics.RawUtf8ByteCount != Encoding.UTF8.GetByteCount(original))
        {
            reason = "Raw character and byte counts do not match the original text.";
            return false;
        }

        var expectedNormalizedCharacters = CodePointCount(normalized);
        var expectedNormalizedCharactersWithoutWhitespace = CodePointCountWithoutWhitespace(normalized);

        if (statistics.NormalizedCharacterCount != expectedNormalizedCharacters ||
            statistics.NormalizedCharacterCountWithoutWhitespace != expectedNormalizedCharactersWithoutWhitespace ||
            statistics.NormalizedUtf8ByteCount != Encoding.UTF8.GetByteCount(normalized))
        {
            reason = "Normalized character and byte counts do not match the normalized text.";
            return false;
        }

        var expectedLines = normalized.Length == 0 ? 0 : normalized.Count(character => character == '\n') + 1;

        if (statistics.LineCount != expectedLines)
        {
            reason = "The line count does not match the normalized text.";
            return false;
        }

        if (statistics.ZwnjCount != normalized.Count(character => character == '\u200C'))
        {
            reason = "The ZWNJ count does not match the normalized text.";
            return false;
        }

        if (statistics.DigitCount != CountDecimalDigits(normalized))
        {
            reason = "The digit count does not match the normalized text.";
            return false;
        }

        if (statistics.TokenCount != tokenMetrics.TotalTokens ||
            statistics.WordTokenCount != tokenMetrics.WordTokens ||
            statistics.PunctuationTokenCount != tokenMetrics.PunctuationTokens ||
            statistics.NumberTokenCount != tokenMetrics.NumberTokens ||
            statistics.UrlTokenCount != tokenMetrics.UrlTokens ||
            statistics.EmailTokenCount != tokenMetrics.EmailTokens ||
            statistics.MentionTokenCount != tokenMetrics.MentionTokens ||
            statistics.HashtagTokenCount != tokenMetrics.HashtagTokens ||
            statistics.EmojiTokenCount != tokenMetrics.EmojiTokens ||
            statistics.SymbolTokenCount != tokenMetrics.SymbolTokens ||
            statistics.UniqueTokenCount != tokenMetrics.UniqueTokens ||
            statistics.UniqueWordCount != tokenMetrics.UniqueWords)
        {
            reason = "Token statistics do not match the returned token list.";
            return false;
        }

        if (tokenMetrics.WordTokens == 0)
        {
            if (statistics.AverageWordLength is not null)
            {
                reason = "The average word length must be null when there are no word tokens.";
                return false;
            }
        }
        else
        {
            if (statistics.AverageWordLength is null ||
                Math.Abs(statistics.AverageWordLength.Value - tokenMetrics.AverageWordLength) > 0.0001)
            {
                reason = "The average word length does not match the word tokens.";
                return false;
            }
        }

        return true;
    }

    private static bool TryComputeTokenMetrics(
        string normalized,
        IReadOnlyList<PersianNlpToken> tokens,
        out TokenMetrics metrics,
        out string reason)
    {
        metrics = default;
        reason = string.Empty;

        var runes = normalized.EnumerateRunes().ToArray();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var uniqueTokenTexts = new HashSet<string>(StringComparer.Ordinal);
        var uniqueWordTexts = new HashSet<string>(StringComparer.Ordinal);
        long wordCodePointLengths = 0;

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];

            if (token is null ||
                token.Index != index ||
                token.Text is null ||
                token.Type is null ||
                !KnownTokenTypes.Contains(token.Type))
            {
                reason = "The token list contains an invalid token entry.";
                return false;
            }

            if (token.Start < 0 ||
                token.End <= token.Start ||
                token.End > runes.Length ||
                !string.Equals(Slice(runes, token.Start, token.End), token.Text, StringComparison.Ordinal))
            {
                reason = "A token does not match the normalized text offsets.";
                return false;
            }

            counts[token.Type] = counts.GetValueOrDefault(token.Type) + 1;
            uniqueTokenTexts.Add(token.Text);

            if (token.Type == "word")
            {
                uniqueWordTexts.Add(token.Text);
                wordCodePointLengths += CodePointCount(token.Text);
            }
        }

        var wordTokens = counts.GetValueOrDefault("word");
        var averageWordLength = wordTokens == 0
            ? 0d
            : Math.Round((double)wordCodePointLengths / wordTokens, 4, MidpointRounding.ToEven);

        metrics = new TokenMetrics(
            tokens.Count,
            wordTokens,
            counts.GetValueOrDefault("punctuation"),
            counts.GetValueOrDefault("number"),
            counts.GetValueOrDefault("url"),
            counts.GetValueOrDefault("email"),
            counts.GetValueOrDefault("mention"),
            counts.GetValueOrDefault("hashtag"),
            counts.GetValueOrDefault("emoji"),
            counts.GetValueOrDefault("symbol"),
            uniqueTokenTexts.Count,
            uniqueWordTexts.Count,
            averageWordLength);

        return true;
    }

    private static string Slice(Rune[] runes, int start, int end)
    {
        var builder = new StringBuilder(end - start);

        for (var index = start; index < end; index++)
        {
            builder.Append(runes[index].ToString());
        }

        return builder.ToString();
    }

    private static int CodePointCount(string value)
    {
        var count = 0;

        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    private static int CodePointCountWithoutWhitespace(string value)
    {
        var count = 0;

        foreach (var rune in value.EnumerateRunes())
        {
            if (!IsWhitespace(rune))
            {
                count++;
            }
        }

        return count;
    }

    private static int CountDecimalDigits(string value)
    {
        var count = 0;

        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsDigit(rune))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsWhitespace(Rune rune) =>
        (rune.Value is >= 0x1C and <= 0x1F) || Rune.IsWhiteSpace(rune);

    private readonly record struct TokenMetrics(
        int TotalTokens,
        int WordTokens,
        int PunctuationTokens,
        int NumberTokens,
        int UrlTokens,
        int EmailTokens,
        int MentionTokens,
        int HashtagTokens,
        int EmojiTokens,
        int SymbolTokens,
        int UniqueTokens,
        int UniqueWords,
        double AverageWordLength);
}
