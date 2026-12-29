using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Common.Models.Ai;
using ZabanLab.Infrastructure.Persistence;

namespace ZabanLab.IntegrationTests.TestSupport;

internal static class JwtTestToken
{
    public static string Create()
    {
        var key = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes("integration-test-signing-key-0123456789abcdef"));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = "ZabanLab.Tests",
            Audience = "ZabanLab.Tests.Client",
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = credentials,
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Name, "persian-nlp-test-user"),
                new Claim(ClaimTypes.Email, "persian-nlp-test@example.org")
            })
        };

        return new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityTokenHandler().CreateToken(descriptor));
    }
}

public sealed class FakePersianNlpClient : IPersianNlpClient
{
    public Exception? Failure { get; set; }

    public int NormalizeCalls { get; private set; }

    public int TokenizeCalls { get; private set; }

    public int StatisticsCalls { get; private set; }

    public int ProcessCalls { get; private set; }

    public int HealthCalls { get; private set; }

    public PersianTextRequest? LastTextRequest { get; private set; }

    public PersianStatisticsRequest? LastStatisticsRequest { get; private set; }

    public PersianAiHealth Health { get; set; } = new(
        true,
        "0.1.0",
        "persian_standard-1.0.0",
        TimeSpan.FromMilliseconds(12));

    public PersianNormalizeResult NormalizeResult { get; set; } = SampleResults.Normalize();

    public PersianTokenizeResult TokenizeResult { get; set; } = SampleResults.Tokenize();

    public PersianStatisticsResult StatisticsResult { get; set; } = SampleResults.StatisticsResult();

    public PersianProcessResult ProcessResult { get; set; } = SampleResults.Process();

    public void Reset()
    {
        Failure = null;
        NormalizeCalls = 0;
        TokenizeCalls = 0;
        StatisticsCalls = 0;
        ProcessCalls = 0;
        HealthCalls = 0;
        Health = new PersianAiHealth(true, "0.1.0", "persian_standard-1.0.0", TimeSpan.FromMilliseconds(12));
        LastTextRequest = null;
        LastStatisticsRequest = null;
    }

    public Task<PersianNormalizeResult> NormalizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        NormalizeCalls++;
        LastTextRequest = request;
        ThrowIfFailed();
        return Task.FromResult(NormalizeResult with { OriginalText = request.Text });
    }

    public Task<PersianTokenizeResult> TokenizeAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        TokenizeCalls++;
        LastTextRequest = request;
        ThrowIfFailed();
        return Task.FromResult(TokenizeResult with { OriginalText = request.Text });
    }

    public Task<PersianStatisticsResult> GetStatisticsAsync(
        PersianStatisticsRequest request,
        CancellationToken cancellationToken = default)
    {
        StatisticsCalls++;
        LastStatisticsRequest = request;
        ThrowIfFailed();
        return Task.FromResult(StatisticsResult with { OriginalText = request.Text });
    }

    public Task<PersianProcessResult> ProcessAsync(
        PersianTextRequest request,
        CancellationToken cancellationToken = default)
    {
        ProcessCalls++;
        LastTextRequest = request;
        ThrowIfFailed();
        return Task.FromResult(ProcessResult with { OriginalText = request.Text });
    }

    public Task<PersianAiHealth> CheckHealthAsync(
        CancellationToken cancellationToken = default)
    {
        HealthCalls++;
        return Task.FromResult(Health);
    }

    private void ThrowIfFailed()
    {
        if (Failure is not null)
        {
            throw Failure;
        }
    }
}

public sealed class PersianNlpApiFactory : WebApplicationFactory<Program>
{
    public FakePersianNlpClient Client { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ZabanLabDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ZabanLabDbContext>>();
            services.RemoveAll<ZabanLabDbContext>();

            services.AddDbContext<ZabanLabDbContext>(options =>
                options.UseInMemoryDatabase($"zabanlab-nlp-{Guid.NewGuid():N}"));

            services.RemoveAll<IPersianNlpClient>();
            services.AddSingleton<IPersianNlpClient>(Client);
        });
    }

    public HttpClient CreateAuthenticatedClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", JwtTestToken.Create());
        return client;
    }
}

internal sealed class RealPersianNlpApiFactory : WebApplicationFactory<Program>
{
    public RealPersianNlpApiFactory(string baseUrl, string apiKey)
    {
        BaseUrl = baseUrl;
        ApiKey = apiKey;
    }

    private string BaseUrl { get; }

    private string ApiKey { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiService:BaseUrl"] = BaseUrl,
                ["AiService:ApiKey"] = ApiKey,
                ["AiService:ProcessingTimeoutSeconds"] = "10",
                ["AiService:HealthTimeoutSeconds"] = "3",
                ["AiService:MaxRetries"] = "0"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ZabanLabDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ZabanLabDbContext>>();
            services.RemoveAll<ZabanLabDbContext>();

            services.AddDbContext<ZabanLabDbContext>(options =>
                options.UseInMemoryDatabase($"zabanlab-real-nlp-{Guid.NewGuid():N}"));
        });
    }
}

internal static class SampleResults
{
    public static PersianAppliedConfiguration AppliedConfiguration() => new(
        new PersianNlpOptions(),
        new PersianTokenizerMetadata("hazm", "0.12.1", "1"));

    public static PersianTextStatistics Statistics() => new(
        10, 9, 20, 10, 9, 20, 1, 1, 2, 2, 2, 2, 2.5,
        0, 0, 0, 0, 0, 0, 0, 0, 1, 0,
        new[] { new PersianTopWord("سلام", 1) });

    public static PersianNormalizeResult Normalize() => new(
        "كتاب هاي من ۱۲۳ تا است.",
        "کتاب‌های من ۱۲۳ تا است.",
        "persian_standard-1.0.0",
        "0.1.0",
        "hash-1",
        new[] { "unicode_nfc", "arabic_yeh_kaf" },
        AppliedConfiguration());

    public static PersianTokenizeResult Tokenize() => new(
        "سلام دنیا",
        "سلام دنیا",
        "persian_standard-1.0.0",
        "0.1.0",
        "hash-1",
        new[] { "unicode_nfc" },
        AppliedConfiguration(),
        new[] { new PersianNlpToken(0, "سلام", "word", 0, 4) });

    public static PersianStatisticsResult StatisticsResult() => new(
        "سلام دنیا",
        "سلام دنیا",
        "persian_standard-1.0.0",
        "0.1.0",
        "hash-1",
        new[] { "unicode_nfc" },
        AppliedConfiguration(),
        Statistics());

    public static PersianProcessResult Process() => new(
        "سلام دنیا",
        "سلام دنیا",
        "persian_standard-1.0.0",
        "0.1.0",
        "hash-1",
        new[] { "unicode_nfc" },
        AppliedConfiguration(),
        new[] { new PersianNlpToken(0, "سلام", "word", 0, 4) },
        Statistics());
}
