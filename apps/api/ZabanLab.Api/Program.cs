using System.Threading.RateLimiting;
using Asp.Versioning;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using ZabanLab.Api.Configuration;
using ZabanLab.Api.Endpoints;
using ZabanLab.Api.Middleware;
using ZabanLab.Api.OpenApi;
using ZabanLab.Api.Options;
using ZabanLab.Api.Services;
using ZabanLab.Application;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Infrastructure;
using ZabanLab.Infrastructure.Options;
using ZabanLab.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// 1. Logging. JSON logs outside Development, readable logs inside Development.
builder.Logging.ClearProviders();

if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddSimpleConsole(options =>
    {
        options.SingleLine = true;
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "HH:mm:ss ";
    });
}
else
{
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    });
}

builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Model.Validation", LogLevel.Error);

// 2. Layers. Domain <- Application <- Infrastructure <- API.
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

builder.Services.AddScoped<ISystemInfoProvider, SystemInfoProvider>();

// 3. HTTP concerns.
builder.Services.AddProblemDetails();

// The built-in OpenAPI document stays at /openapi/v1.json. Swagger UI reads the
// Swashbuckle document at /swagger/v1/swagger.json. Both share the same route metadata.
var swaggerEnabled = builder.Configuration.GetValue("Swagger:Enabled", builder.Environment.IsDevelopment());

builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeDocumentTransformer>();
    options.AddDocumentTransformer<VersionedPathDocumentTransformer>();
    options.AddOperationTransformer<BearerSecurityRequirementOperationTransformer>();
});

if (swaggerEnabled)
{
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "ZabanLab API",
            Version = "v1",
            Description = "Persian NLP research platform API: authentication, user management, research projects, project collaboration, review workflow, datasets and corpus management, and audit history."
        });

        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description =
                "JWT access token from POST /api/v1/auth/login. " +
                "Send it as: Authorization: Bearer <accessToken>."
        });

        options.OperationFilter<BearerSecurityRequirementOperationFilter>();
        options.DocumentFilter<VersionedPathDocumentFilter>();
    });
}

builder.Services
    .AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.AssumeDefaultVersionWhenUnspecified = false;
        options.ReportApiVersions = true;
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    });

var corsOptions = builder.Configuration.GetSection(CorsOptions.SectionName).Get<CorsOptions>() ?? new CorsOptions();
builder.Services.AddCors(options =>
{
    options.AddPolicy("Default", policy =>
    {
        if (corsOptions.AllowedOrigins.Length == 0)
        {
            // No browser origin is trusted by default.
            return;
        }

        policy
            .WithOrigins(corsOptions.AllowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var rateLimitOptions = builder.Configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
    ?? new RateLimitingOptions();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, rateLimitOptions.PermitLimit),
                Window = TimeSpan.FromSeconds(Math.Max(1, rateLimitOptions.WindowSeconds)),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    // Stricter budget for authentication, so password guessing is expensive.
    options.AddPolicy(RateLimitPolicies.Authentication, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"auth:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, rateLimitOptions.AuthPermitLimit),
                Window = TimeSpan.FromSeconds(Math.Max(1, rateLimitOptions.AuthWindowSeconds)),
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    options.OnRejected = (context, _) =>
    {
        // The lease knows the remaining window of the limiter that rejected the request,
        // so the auth policy reports its own window, not the global one.
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var value)
            ? value
            : TimeSpan.FromSeconds(Math.Max(1, rateLimitOptions.WindowSeconds));

        context.HttpContext.Response.Headers.RetryAfter =
            Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();

        return ValueTask.CompletedTask;
    };
});

builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy("The API process responds."), tags: ["live"]);

var app = builder.Build();

// 4. Request pipeline.
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Configuration.GetValue("Security:UseHttpsRedirection", false))
{
    app.UseHttpsRedirection();
}

app.UseCors("Default");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "ZabanLab API v1");
        options.DocumentTitle = "ZabanLab API";
    });
}

// 5. Endpoints. Every public route lives under /api/v{version}.
var apiVersionSet = app
    .NewApiVersionSet()
    .HasApiVersion(new ApiVersion(1, 0))
    .ReportApiVersions()
    .Build();

var api = app
    .MapGroup("api/v{version:apiVersion}")
    .WithApiVersionSet(apiVersionSet)
    .WithTags("ZabanLab");

api.MapHealthEndpoints();
api.MapTextAnalysisEndpoints();
api.MapSystemEndpoints();
api.MapAuthEndpoints();
api.MapUserEndpoints();
api.MapProjectEndpoints();
api.MapProjectMemberEndpoints();
api.MapProjectReviewEndpoints();
api.MapProjectActivityEndpoints();
api.MapProjectAuditEndpoints();
api.MapDatasetEndpoints();
api.MapDatasetVersionEndpoints();
api.MapDatasetDocumentEndpoints();
api.MapDatasetAssetEndpoints();
api.MapAnalysisRunEndpoints();

app.MapOpenApi();

// 5b. Administrative bootstrap. It promotes an existing account and exits, so no default
//     user or password is ever created. Example:
//     dotnet run --project apps/api/ZabanLab.Api -- --promote-admin admin@example.org
var promoteAdminIndex = Array.IndexOf(args, "--promote-admin");

if (promoteAdminIndex >= 0 && promoteAdminIndex + 1 < args.Length)
{
    var promoted = await app.Services.PromoteUserToAdministratorAsync(args[promoteAdminIndex + 1]);

    Environment.ExitCode = promoted ? 0 : 1;
    return;
}

// 6. Optional startup database work. Both switches are off by default, so the API starts
//    without PostgreSQL. Containers and release pipelines turn them on intentionally.
var databaseOptions = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
await app.Services.InitializeDatabaseAsync(
    databaseOptions.MigrateOnStartup,
    databaseOptions.SeedRolesOnStartup);

app.Run();

/// <summary>
/// Entry point marker for WebApplicationFactory in integration tests.
/// </summary>
public partial class Program;
