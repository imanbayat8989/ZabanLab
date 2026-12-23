using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.Identity;

namespace ZabanLab.UnitTests.Domain;

public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset IssuedAt = new(2026, 2, 1, 10, 0, 0, TimeSpan.Zero);

    private static string Hash(char fill) => new(fill, RefreshToken.HashLength);

    [Fact]
    public void Issue_SetsExpiryFromLifetime()
    {
        var token = RefreshToken.Issue(Guid.CreateVersion7(), Hash('a'), IssuedAt, TimeSpan.FromDays(7));

        Assert.Equal(IssuedAt, token.CreatedAtUtc);
        Assert.Equal(IssuedAt.AddDays(7), token.ExpiresAtUtc);
        Assert.False(token.IsRevoked);
        Assert.True(token.IsActive(IssuedAt.AddDays(6)));
    }

    [Fact]
    public void IsActive_IsFalseAtExpiry()
    {
        var token = RefreshToken.Issue(Guid.CreateVersion7(), Hash('b'), IssuedAt, TimeSpan.FromMinutes(30));

        Assert.False(token.IsExpired(IssuedAt.AddMinutes(29)));
        Assert.True(token.IsExpired(IssuedAt.AddMinutes(30)));
        Assert.False(token.IsActive(IssuedAt.AddMinutes(30)));
    }

    [Fact]
    public void Revoke_RecordsReplacementAndIsIdempotent()
    {
        var token = RefreshToken.Issue(Guid.CreateVersion7(), Hash('c'), IssuedAt, TimeSpan.FromDays(1));

        token.Revoke(IssuedAt.AddMinutes(5), Hash('d'));
        token.Revoke(IssuedAt.AddHours(2), Hash('e'));

        Assert.True(token.IsRevoked);
        Assert.Equal(IssuedAt.AddMinutes(5), token.RevokedAtUtc);
        Assert.Equal(Hash('d'), token.ReplacedByTokenHash);
        Assert.False(token.IsActive(IssuedAt.AddMinutes(6)));
    }

    [Fact]
    public void Issue_RejectsEmptyUser()
    {
        Assert.Throws<DomainValidationException>(() =>
            RefreshToken.Issue(Guid.Empty, Hash('f'), IssuedAt, TimeSpan.FromDays(1)));
    }

    [Fact]
    public void Issue_RejectsWrongHashLength()
    {
        Assert.Throws<DomainValidationException>(() =>
            RefreshToken.Issue(Guid.CreateVersion7(), "too-short", IssuedAt, TimeSpan.FromDays(1)));
    }

    [Fact]
    public void Issue_RejectsNonPositiveLifetime()
    {
        Assert.Throws<DomainValidationException>(() =>
            RefreshToken.Issue(Guid.CreateVersion7(), Hash('g'), IssuedAt, TimeSpan.Zero));
    }
}
