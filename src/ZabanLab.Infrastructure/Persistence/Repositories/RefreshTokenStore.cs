using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core persistence for refresh tokens. Rotation uses one compare-and-set statement inside
/// a transaction, so two concurrent refresh calls cannot both succeed.
/// </summary>
public sealed class RefreshTokenStore : IRefreshTokenStore
{
    private readonly ZabanLabDbContext _dbContext;

    public RefreshTokenStore(ZabanLabDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        await _dbContext.RefreshTokens.AddAsync(token, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        _dbContext.RefreshTokens
            .AsNoTracking()
            .FirstOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

    public async Task<bool> TryRotateAsync(
        string tokenHash,
        DateTimeOffset revokedAtUtc,
        RefreshToken replacement,
        CancellationToken cancellationToken)
    {
        // The connection uses a retrying execution strategy, so the whole transaction must run
        // inside the strategy. Otherwise EF Core throws for a user-initiated transaction.
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            // A retry starts from a clean tracker, so the replacement is inserted exactly once.
            _dbContext.ChangeTracker.Clear();

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Expiry is part of the compare-and-set, so a token that expires between the read
            // and this update cannot be rotated. The replacement must belong to the same user.
            var affected = await _dbContext.RefreshTokens
                .Where(token =>
                    token.TokenHash == tokenHash &&
                    token.UserId == replacement.UserId &&
                    token.RevokedAtUtc == null &&
                    token.ExpiresAtUtc > revokedAtUtc)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(token => token.RevokedAtUtc, revokedAtUtc)
                        .SetProperty(token => token.ReplacedByTokenHash, replacement.TokenHash),
                    cancellationToken);

            if (affected != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            _dbContext.RefreshTokens.Add(replacement);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });
    }

    public Task RevokeAsync(
        string tokenHash,
        Guid userId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken) =>
        _dbContext.RefreshTokens
            .Where(token =>
                token.TokenHash == tokenHash &&
                token.UserId == userId &&
                token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAtUtc, revokedAtUtc),
                cancellationToken);

    public async Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken)
    {
        var affected = await _dbContext.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.RevokedAtUtc, revokedAtUtc),
                cancellationToken);

        return affected;
    }
}
