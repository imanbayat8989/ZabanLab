using System.Text;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Models.Ai;

namespace ZabanLab.IntegrationTests.TestSupport;

/// <summary>
/// Deterministic in-memory NLP client for worker and API integration tests.
/// No live Python service is required.
/// </summary>
public sealed class FakeAnalysisWorkerNlpClient : IPersianNlpClient
{
    private readonly object _gate = new();
    private readonly List<PersianTextRequest> _requests = [];

    public Func<PersianTextRequest, CancellationToken, Task<PersianProcessResult>>? ProcessHandler { get; set; }

    public int ProcessCallCount
    {
        get
        {
            lock (_gate)
            {
                return _requests.Count;
            }
        }
    }

    public IReadOnlyList<PersianTextRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return _requests.ToArray();
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _requests.Clear();
        }

        ProcessHandler = null;
    }

    public Task<PersianProcessResult> ProcessAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _requests.Add(request);
        }

        if (ProcessHandler is { } handler)
        {
            return handler(request, cancellationToken);
        }

        return Task.FromResult(BuildDefault(request));
    }

    public static PersianProcessResult BuildDefault(
        PersianTextRequest request,
        string pipelineVersion = "persian_standard-1.0.0",
        string serviceVersion = "0.1.0",
        string configurationHash = "python-integration-configuration-hash")
    {
        var text = request.Text;
        var runes = text.EnumerateRunes().ToArray();
        var tokens = new List<PersianNlpToken>();
        var position = 0;

        while (position < runes.Length)
        {
            if (Rune.IsWhiteSpace(runes[position]))
            {
                position++;
                continue;
            }

            var start = position;

            while (position < runes.Length && !Rune.IsWhiteSpace(runes[position]))
            {
                position++;
            }

            var tokenText = string.Concat(runes[start..position].Select(rune => rune.ToString()));
            tokens.Add(new PersianNlpToken(tokens.Count, tokenText, "word", start, position));
        }

        var tokenCount = tokens.Count;
        var uniqueCount = tokens.Select(token => token.Text).Distinct(StringComparer.Ordinal).Count();
        var withoutWhitespace = runes.Count(rune => !Rune.IsWhiteSpace(rune));
        var lines = text.Length == 0 ? 0 : text.Count(character => character == '\n') + 1;
        var statistics = new PersianTextStatistics(
            RawCharacterCount: runes.Length,
            RawCharacterCountWithoutWhitespace: withoutWhitespace,
            RawUtf8ByteCount: System.Text.Encoding.UTF8.GetByteCount(text),
            NormalizedCharacterCount: runes.Length,
            NormalizedCharacterCountWithoutWhitespace: withoutWhitespace,
            NormalizedUtf8ByteCount: System.Text.Encoding.UTF8.GetByteCount(text),
            LineCount: lines,
            SentenceCount: 1,
            TokenCount: tokenCount,
            WordTokenCount: tokenCount,
            UniqueTokenCount: uniqueCount,
            UniqueWordCount: uniqueCount,
            AverageWordLength: tokenCount == 0
                ? null
                : Math.Round(tokens.Average(token => token.Text.EnumerateRunes().Count()), 4, MidpointRounding.ToEven),
            PunctuationTokenCount: 0,
            NumberTokenCount: 0,
            UrlTokenCount: 0,
            EmailTokenCount: 0,
            MentionTokenCount: 0,
            HashtagTokenCount: 0,
            EmojiTokenCount: 0,
            SymbolTokenCount: 0,
            ZwnjCount: text.Count(character => character == '\u200C'),
            DigitCount: runes.Count(Rune.IsDigit),
            TopWords: Array.Empty<PersianTopWord>());

        return new PersianProcessResult(
            text,
            text,
            pipelineVersion,
            serviceVersion,
            configurationHash,
            new[] { "unicode_nfc" },
            new PersianAppliedConfiguration(
                request.Options ?? new PersianNlpOptions(),
                new PersianTokenizerMetadata("hazm", "0.12.1", "1")),
            tokens,
            statistics);
    }

    public Task<PersianNormalizeResult> NormalizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PersianTokenizeResult> TokenizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PersianStatisticsResult> GetStatisticsAsync(
        PersianStatisticsRequest request,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PersianAiHealth> CheckHealthAsync(CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
