using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

public sealed class AnalysisDocumentResultRepository : IAnalysisDocumentResultRepository
{
    private readonly ZabanLabDbContext _dbContext;

    public AnalysisDocumentResultRepository(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<AnalysisDocumentResult?> GetAsync(
        Guid runId,
        Guid documentId,
        CancellationToken cancellationToken = default) =>
        _dbContext.AnalysisDocumentResults
            .AsNoTracking()
            .FirstOrDefaultAsync(
                result => result.AnalysisRunId == runId && result.DatasetDocumentId == documentId,
                cancellationToken);

    public async Task<(IReadOnlyList<AnalysisDocumentResult> Items, int TotalCount)> ListAsync(
        Guid runId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.AnalysisDocumentResults
            .AsNoTracking()
            .Where(result => result.AnalysisRunId == runId);

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderBy(result => result.DocumentOrder)
            .ThenBy(result => result.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<IReadOnlyList<AnalysisDocumentResultIdentity>> GetIdentitiesAsync(
        Guid runId,
        CancellationToken cancellationToken = default) =>
        await _dbContext.AnalysisDocumentResults
            .AsNoTracking()
            .Where(result => result.AnalysisRunId == runId)
            .OrderBy(result => result.DocumentOrder)
            .ThenBy(result => result.Id)
            .Select(result => new AnalysisDocumentResultIdentity(
                result.DatasetDocumentId,
                result.TextHash,
                result.DocumentOrder,
                result.Status))
            .ToListAsync(cancellationToken);

    public async Task<AnalysisResultAggregates> GetAggregatesAsync(
        Guid runId,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.AnalysisDocumentResults
            .AsNoTracking()
            .Where(result => result.AnalysisRunId == runId);

        var completedCount = await query.CountAsync(
            result => result.Status == AnalysisDocumentStatus.Completed,
            cancellationToken);
        var failedCount = await query.CountAsync(
            result => result.Status == AnalysisDocumentStatus.Failed,
            cancellationToken);

        var sums = await query
            .GroupBy(_ => 1)
            .Select(group => new
            {
                RawCharacters = group.Sum(result => (long)result.RawCharacterCount),
                RawCharactersWithoutWhitespace = group.Sum(result => (long)result.RawCharacterCountWithoutWhitespace),
                RawUtf8Bytes = group.Sum(result => (long)result.RawUtf8ByteCount),
                NormalizedCharacters = group.Sum(result => (long)result.NormalizedCharacterCount),
                NormalizedCharactersWithoutWhitespace = group.Sum(result => (long)result.NormalizedCharacterCountWithoutWhitespace),
                NormalizedUtf8Bytes = group.Sum(result => (long)result.NormalizedUtf8ByteCount),
                Lines = group.Sum(result => (long)result.LineCount),
                Sentences = group.Sum(result => (long)result.SentenceCount),
                Tokens = group.Sum(result => (long)result.TokenCount),
                WordTokens = group.Sum(result => (long)result.WordTokenCount),
                PunctuationTokens = group.Sum(result => (long)result.PunctuationTokenCount),
                NumberTokens = group.Sum(result => (long)result.NumberTokenCount),
                UrlTokens = group.Sum(result => (long)result.UrlTokenCount),
                EmailTokens = group.Sum(result => (long)result.EmailTokenCount),
                MentionTokens = group.Sum(result => (long)result.MentionTokenCount),
                HashtagTokens = group.Sum(result => (long)result.HashtagTokenCount),
                EmojiTokens = group.Sum(result => (long)result.EmojiTokenCount),
                SymbolTokens = group.Sum(result => (long)result.SymbolTokenCount),
                Zwnj = group.Sum(result => (long)result.ZwnjCount),
                Digits = group.Sum(result => (long)result.DigitCount)
            })
            .FirstOrDefaultAsync(cancellationToken);

        return new AnalysisResultAggregates(
            completedCount,
            failedCount,
            sums?.RawCharacters ?? 0,
            sums?.RawCharactersWithoutWhitespace ?? 0,
            sums?.RawUtf8Bytes ?? 0,
            sums?.NormalizedCharacters ?? 0,
            sums?.NormalizedCharactersWithoutWhitespace ?? 0,
            sums?.NormalizedUtf8Bytes ?? 0,
            sums?.Lines ?? 0,
            sums?.Sentences ?? 0,
            sums?.Tokens ?? 0,
            sums?.WordTokens ?? 0,
            sums?.PunctuationTokens ?? 0,
            sums?.NumberTokens ?? 0,
            sums?.UrlTokens ?? 0,
            sums?.EmailTokens ?? 0,
            sums?.MentionTokens ?? 0,
            sums?.HashtagTokens ?? 0,
            sums?.EmojiTokens ?? 0,
            sums?.SymbolTokens ?? 0,
            sums?.Zwnj ?? 0,
            sums?.Digits ?? 0);
    }
}
