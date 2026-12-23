using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ZabanLab.Infrastructure.Authentication;
using ZabanLab.Infrastructure.Options;
using ZabanLab.UnitTests.TestDoubles;

namespace ZabanLab.UnitTests.Infrastructure;

public sealed class JwtTokenServiceTests
{
    private const string SigningKey = "unit-test-signing-key-with-enough-length-1234567890";

    [Fact]
    public async Task CreateAccessToken_ProducesAValidSignedTokenWithRoles()
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = "ZabanLab.Tests",
            Audience = "ZabanLab.Tests.Client",
            SigningKey = SigningKey,
            AccessTokenLifetimeMinutes = 30
        });

        var clock = FixedClock.Default;
        var service = new JwtTokenService(options, clock);
        var userId = Guid.CreateVersion7();

        var accessToken = service.CreateAccessToken(userId, "researcher", "researcher@example.org", ["Researcher"]);

        Assert.False(string.IsNullOrWhiteSpace(accessToken.Token));
        Assert.Equal(clock.UtcNow.AddMinutes(30), accessToken.ExpiresAtUtc);
        Assert.Equal("Bearer", accessToken.TokenType);

        var validation = await new JsonWebTokenHandler().ValidateTokenAsync(accessToken.Token, new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = "ZabanLab.Tests",
            ValidateAudience = true,
            ValidAudience = "ZabanLab.Tests.Client",
            ValidateLifetime = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role
        });

        Assert.True(validation.IsValid, validation.Exception?.Message);

        var identity = validation.ClaimsIdentity;
        Assert.Equal(userId.ToString(), identity.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.Equal("researcher", identity.FindFirst(ClaimTypes.Name)?.Value);
        Assert.True(identity.HasClaim(ClaimTypes.Role, "Researcher"));
        Assert.Equal("ZabanLab.Tests", validation.Issuer);
    }

    [Fact]
    public async Task CreateAccessToken_WithoutEmail_OmitsEmailClaim()
    {
        var service = new JwtTokenService(
            Options.Create(new JwtOptions { SigningKey = SigningKey }),
            FixedClock.Default);

        var token = service.CreateAccessToken(Guid.CreateVersion7(), "researcher", null, []);

        var validation = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = false,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey))
        });

        Assert.DoesNotContain(validation.ClaimsIdentity.Claims, claim => claim.Type == ClaimTypes.Email);
    }
}
