using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Projects;
using ZabanLab.Application.Modules.TextAnalysis.Contracts;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Infrastructure.Authentication;
using ZabanLab.Infrastructure.Identity;
using ZabanLab.Infrastructure.Options;
using ZabanLab.Infrastructure.Persistence;
using ZabanLab.Infrastructure.Persistence.HealthChecks;
using ZabanLab.Infrastructure.Persistence.Repositories;
using ZabanLab.Infrastructure.Services;
using ZabanLab.Infrastructure.Storage;

namespace ZabanLab.Infrastructure;

/// <summary>
/// Composition of persistence, identity, authentication, caching and external services.
/// The API calls this once; no other project knows these implementations.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddHttpContextAccessor();

        AddDatabase(services, configuration, environment);
        AddDatasetStorage(services, configuration, environment);
        AddIdentity(services);
        AddAuthentication(services, configuration, environment);
        AddCaching(services, configuration);
        AddAiServiceClient(services, configuration);
        AddPersianNlpClient(services, configuration, environment);

        services.AddScoped<ICurrentUser, HttpContextCurrentUser>();
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();
        services.AddScoped<IUserAccountService, UserAccountService>();
        services.AddScoped<IResearchProjectRepository, ResearchProjectRepository>();
        services.AddScoped<IProjectMemberRepository, ProjectMemberRepository>();
        services.AddScoped<IProjectReviewRepository, ProjectReviewRepository>();
        services.AddScoped<IProjectActivityRepository, ProjectActivityRepository>();
        services.AddScoped<IProjectWorkflowExecutor, ProjectWorkflowExecutor>();
        services.AddScoped<IDatasetRepository, DatasetRepository>();
        services.AddScoped<IDatasetVersionRepository, DatasetVersionRepository>();
        services.AddScoped<IDatasetDocumentRepository, DatasetDocumentRepository>();
        services.AddScoped<IDatasetAssetRepository, DatasetAssetRepository>();
        services.AddScoped<IDatasetValidationRepository, DatasetValidationRepository>();
        services.AddScoped<IDatasetActivityRepository, DatasetActivityRepository>();
        services.AddScoped<IAnalysisRunRepository, AnalysisRunRepository>();
        services.AddScoped<IAnalysisDocumentResultRepository, AnalysisDocumentResultRepository>();

        services.AddOptions<AnalysisWorkerOptions>()
            .Bind(configuration.GetSection(AnalysisWorkerOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AnalysisWorkerOptions>, AnalysisWorkerOptionsValidator>();
        services.AddScoped<AnalysisRunProcessor>();
        services.AddHostedService<AnalysisRunWorker>();

        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>(name: "database", tags: ["ready"]);

        return services;
    }

    private static void AddDatabase(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("Default");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "No database connection string is configured. " +
                "Set the environment variable ConnectionStrings__Default " +
                "(for example: Host=localhost;Port=5432;Database=zabanlab;Username=zabanlab;Password=...).");
        }

        var databaseOptions = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>()
            ?? new DatabaseOptions();

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));

        services.AddDbContext<ZabanLabDbContext>(options =>
        {
            options.UseNpgsql(
                connectionString,
                npgsql =>
                {
                    npgsql.MigrationsAssembly(typeof(ZabanLabDbContext).Assembly.FullName);
                    npgsql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorCodesToAdd: null);
                    npgsql.CommandTimeout(databaseOptions.CommandTimeoutSeconds);
                });

            if (environment.IsDevelopment())
            {
                options.EnableDetailedErrors();
                options.EnableSensitiveDataLogging(false);
            }
        });
    }

    private static void AddDatasetStorage(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<StorageOptions>>(
            new StorageOptionsValidator(environment));

        services.AddScoped<LocalFileStorage>();
        services.AddScoped<IFileStorage>(serviceProvider =>
            serviceProvider.GetRequiredService<LocalFileStorage>());

        // Replace the Application default with the validated host configuration.
        services.RemoveAll<DatasetAssetUploadOptions>();
        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<StorageOptions>>().Value;

            return new DatasetAssetUploadOptions
            {
                MaxFileSizeBytes = options.MaxFileSizeBytes,
                AllowedExtensions = new HashSet<string>(
                    StorageOptionsValidation.NormalizeAllowedExtensions(options.AllowedExtensions),
                    StringComparer.OrdinalIgnoreCase)
            };
        });
    }

    private static void AddIdentity(IServiceCollection services)
    {
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;

                options.Password.RequiredLength = 12;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

                options.SignIn.RequireConfirmedEmail = false;
                // Identity key lengths are set in ZabanLabDbContext.OnModelCreating.
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<ZabanLabDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();
    }

    private static void AddAuthentication(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var jwtOptions = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

        if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey))
        {
            if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            {
                throw new InvalidOperationException(
                    "Jwt:SigningKey is missing. Set the environment variable Jwt__SigningKey to a random " +
                    $"value of at least {JwtOptions.MinimumSigningKeyLength} characters before starting in {environment.EnvironmentName}.");
            }

            // Development and tests only: an ephemeral key keeps the host secure and startable.
            // Tokens stop working after a restart, which is intended.
            jwtOptions.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        }

        if (jwtOptions.SigningKey.Length < JwtOptions.MinimumSigningKeyLength)
        {
            throw new InvalidOperationException(
                $"Jwt:SigningKey must have at least {JwtOptions.MinimumSigningKeyLength} characters.");
        }

        services.Configure<JwtOptions>(options =>
        {
            options.Issuer = jwtOptions.Issuer;
            options.Audience = jwtOptions.Audience;
            options.SigningKey = jwtOptions.SigningKey;
            options.AccessTokenLifetimeMinutes = jwtOptions.AccessTokenLifetimeMinutes;
            options.ClockSkewSeconds = jwtOptions.ClockSkewSeconds;
            options.RefreshTokenLifetimeDays = jwtOptions.RefreshTokenLifetimeDays;
        });

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey));

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwtOptions.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwtOptions.Audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    NameClaimType = ClaimTypes.Name,
                    RoleClaimType = ClaimTypes.Role,
                    ClockSkew = TimeSpan.FromSeconds(jwtOptions.ClockSkewSeconds)
                };

                // One JSON error shape for 401 and 403, the same as the exception middleware.
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = JwtBearerErrorResponses.WriteUnauthorizedAsync,
                    OnForbidden = JwtBearerErrorResponses.WriteForbiddenAsync
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.AdministratorOnly, policy =>
                policy.RequireAuthenticatedUser().RequireRole(RoleNames.Administrator))
            .AddPolicy(AuthorizationPolicies.ResearcherOnly, policy =>
                policy.RequireAuthenticatedUser().RequireRole(RoleNames.Researcher, RoleNames.Administrator))
            .AddPolicy(AuthorizationPolicies.ReviewerOnly, policy =>
                policy.RequireAuthenticatedUser().RequireRole(RoleNames.Reviewer));
    }

    private static void AddCaching(IServiceCollection services, IConfiguration configuration)
    {
        var redisOptions = configuration.GetSection(RedisOptions.SectionName).Get<RedisOptions>() ?? new RedisOptions();

        services.Configure<RedisOptions>(configuration.GetSection(RedisOptions.SectionName));

        if (redisOptions.Enabled)
        {
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisOptions.ConnectionString;
                options.InstanceName = redisOptions.InstanceName;
            });
        }
        else
        {
            services.AddDistributedMemoryCache();
        }

        services.AddScoped<ICacheService, DistributedCacheService>();
    }

    private static void AddAiServiceClient(IServiceCollection services, IConfiguration configuration)
    {
        var aiOptions = configuration.GetSection(AiServiceOptions.SectionName).Get<AiServiceOptions>() ?? new AiServiceOptions();

        services.Configure<AiServiceOptions>(configuration.GetSection(AiServiceOptions.SectionName));

        services.AddHttpClient<IAiServiceClient, AiServiceClient>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<AiServiceOptions>>().Value;
            var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";

            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds));
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        });
    }

    internal static void AddPersianNlpClient(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var aiOptions = configuration.GetSection(AiServiceOptions.SectionName).Get<AiServiceOptions>()
            ?? new AiServiceOptions();

        services.Configure<AiServiceOptions>(configuration.GetSection(AiServiceOptions.SectionName));

        if (string.IsNullOrWhiteSpace(aiOptions.BaseUrl)
            || !Uri.TryCreate(aiOptions.BaseUrl.Trim(), UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "AiService:BaseUrl must be an absolute http or https URL.");
        }

        if (string.IsNullOrWhiteSpace(aiOptions.ApiKey)
            && !environment.IsDevelopment()
            && !environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException(
                $"AiService:ApiKey is missing. Set the environment variable AiService__ApiKey " +
                $"before starting in {environment.EnvironmentName}.");
        }

        services.AddHttpClient<IPersianNlpClient, PersianNlpClient>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<AiServiceOptions>>().Value;
            var baseUrl = options.BaseUrl.Trim().TrimEnd('/') + "/";

            client.BaseAddress = new Uri(baseUrl);
            // Processing and health deadlines are enforced per operation with linked CTS.
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        }).ConfigurePrimaryHttpMessageHandler(() =>
            new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(Math.Max(1, aiOptions.ConnectTimeoutSeconds))
            });
    }
}

/// <summary>
/// Names of authorization policies. They are shared with endpoints.
/// </summary>
public static class AuthorizationPolicies
{
    public const string AdministratorOnly = "AdministratorOnly";
    public const string ResearcherOnly = "ResearcherOnly";
    public const string ReviewerOnly = "ReviewerOnly";
}
