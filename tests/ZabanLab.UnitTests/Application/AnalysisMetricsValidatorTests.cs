using System.Text;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Application;

public sealed class AnalysisMetricsValidatorTests
{
    [Theory]
    [InlineData("سلام دنیا")]
    [InlineData("سلام\u200Cدنیا")]
    [InlineData("  سلام   دنیا  ")]
    [InlineData("سلام، دنیا!")]
    [InlineData("Hello دنیا 123")]
    [InlineData("۱۲۳ ٤٥٦ 789")]
    [InlineData("سلام\nدنیا")]
    [InlineData("😀 سلام")]
    public void TryValidate_AcceptsConsistentFakeResponses(string text)
    {
        var result = InMemoryAnalysisNlpClient.BuildResult(new PersianTextRequest(text));

        Assert.True(AnalysisMetricsValidator.TryValidate(result, out var reason), reason);
    }

    [Fact]
    public void TryValidate_AcceptsEmptyText()
    {
        var result = InMemoryAnalysisNlpClient.BuildResult(new PersianTextRequest(string.Empty));

        Assert.True(AnalysisMetricsValidator.TryValidate(result, out var reason), reason);
    }

    [Fact]
    public void TryValidate_ValidatesTypedTokensAgainstStatistics()
    {
        var normalized = "سلام 123، دنیا\u200Cها!";
        var tokens = new[]
        {
            new PersianNlpToken(0, "سلام", "word", 0, 4),
            new PersianNlpToken(1, "123", "number", 5, 8),
            new PersianNlpToken(2, "،", "punctuation", 8, 9),
            new PersianNlpToken(3, "دنیا\u200Cها", "word", 10, 17),
            new PersianNlpToken(4, "!", "punctuation", 17, 18)
        };
        var result = BuildResult(normalized, tokens);

        Assert.True(AnalysisMetricsValidator.TryValidate(result, out var reason), reason);
    }

    [Fact]
    public void TryValidate_RejectsStatisticsThatDoNotMatchContent()
    {
        var result = InMemoryAnalysisNlpClient.BuildResult(new PersianTextRequest("سلام دنیا 123"));

        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { TokenCount = result.Statistics.TokenCount + 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { RawCharacterCount = result.Statistics.RawCharacterCount + 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { RawCharacterCountWithoutWhitespace = 0 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { RawUtf8ByteCount = result.Statistics.RawUtf8ByteCount - 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { NormalizedCharacterCount = result.Statistics.NormalizedCharacterCount + 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { NormalizedCharacterCountWithoutWhitespace = 0 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { NormalizedUtf8ByteCount = result.Statistics.NormalizedUtf8ByteCount - 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { LineCount = 2 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { ZwnjCount = 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { DigitCount = 0 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { UniqueTokenCount = 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { WordTokenCount = result.Statistics.WordTokenCount - 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { EmojiTokenCount = 1 } },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            result with { Statistics = result.Statistics with { AverageWordLength = 99 } },
            out _));
    }

    [Fact]
    public void TryValidate_RejectsInvalidTokensAndOffsets()
    {
        var valid = InMemoryAnalysisNlpClient.BuildResult(new PersianTextRequest("سلام دنیا"));

        Assert.False(AnalysisMetricsValidator.TryValidate(
            valid with { Tokens = [valid.Tokens[0] with { End = 99 }] },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            valid with { Tokens = [valid.Tokens[0] with { Text = "دیگر" }] },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            valid with { Tokens = [valid.Tokens[0] with { Type = "unknown" }] },
            out _));
        Assert.False(AnalysisMetricsValidator.TryValidate(
            valid with { Tokens = [valid.Tokens[0] with { Index = 5 }] },
            out _));
    }

    private static PersianProcessResult BuildResult(
        string text,
        IReadOnlyList<PersianNlpToken> tokens)
    {
        var runes = text.EnumerateRunes().ToArray();
        var wordTokens = tokens.Where(token => token.Type == "word").ToArray();
        var uniqueTokenTexts = tokens.Select(token => token.Text).Distinct(StringComparer.Ordinal).Count();
        var uniqueWordTexts = wordTokens.Select(token => token.Text).Distinct(StringComparer.Ordinal).Count();
        var withoutWhitespace = runes.Length - runes.Count(rune => Rune.IsWhiteSpace(rune));
        var statistics = new PersianTextStatistics(
            RawCharacterCount: runes.Length,
            RawCharacterCountWithoutWhitespace: withoutWhitespace,
            RawUtf8ByteCount: System.Text.Encoding.UTF8.GetByteCount(text),
            NormalizedCharacterCount: runes.Length,
            NormalizedCharacterCountWithoutWhitespace: withoutWhitespace,
            NormalizedUtf8ByteCount: System.Text.Encoding.UTF8.GetByteCount(text),
            LineCount: text.Length == 0 ? 0 : text.Count(character => character == '\n') + 1,
            SentenceCount: 1,
            TokenCount: tokens.Count,
            WordTokenCount: wordTokens.Length,
            UniqueTokenCount: uniqueTokenTexts,
            UniqueWordCount: uniqueWordTexts,
            AverageWordLength: wordTokens.Length == 0
                ? null
                : Math.Round(
                    wordTokens.Average(token => token.Text.EnumerateRunes().Count()),
                    4,
                    MidpointRounding.ToEven),
            PunctuationTokenCount: tokens.Count(token => token.Type == "punctuation"),
            NumberTokenCount: tokens.Count(token => token.Type == "number"),
            UrlTokenCount: tokens.Count(token => token.Type == "url"),
            EmailTokenCount: tokens.Count(token => token.Type == "email"),
            MentionTokenCount: tokens.Count(token => token.Type == "mention"),
            HashtagTokenCount: tokens.Count(token => token.Type == "hashtag"),
            EmojiTokenCount: tokens.Count(token => token.Type == "emoji"),
            SymbolTokenCount: tokens.Count(token => token.Type == "symbol"),
            ZwnjCount: text.Count(character => character == '\u200C'),
            DigitCount: runes.Count(Rune.IsDigit),
            TopWords: Array.Empty<PersianTopWord>());

        return new PersianProcessResult(
            text,
            text,
            "persian_standard-1.0.0",
            "0.1.0",
            "python-configuration-hash",
            new[] { "unicode_nfc" },
            new PersianAppliedConfiguration(
                new PersianNlpOptions(),
                new PersianTokenizerMetadata("hazm", "0.12.1", "1")),
            tokens,
            statistics);
    }
}
