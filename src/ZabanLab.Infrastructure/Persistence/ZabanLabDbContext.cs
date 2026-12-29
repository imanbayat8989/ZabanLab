using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ZabanLab.Application.Common.Abstractions;
using ZabanLab.Domain.Common;
using ZabanLab.Domain.Modules.AiModels;
using ZabanLab.Domain.Modules.ApiKeys;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Evaluation;
using ZabanLab.Domain.Modules.Identity;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Domain.Modules.TextAnalysis;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence;

/// <summary>
/// The single write database of the modular monolith. Identity tables live here too,
/// so one transaction can cover identity data and domain data.
/// </summary>
public sealed class ZabanLabDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>
{
    private readonly ICurrentUser? _currentUser;
    private readonly IDateTimeProvider? _clock;

    public ZabanLabDbContext(
        DbContextOptions<ZabanLabDbContext> options,
        ICurrentUser? currentUser = null,
        IDateTimeProvider? clock = null)
        : base(options)
    {
        _currentUser = currentUser;
        _clock = clock;
    }

    public DbSet<ResearchProject> ResearchProjects => Set<ResearchProject>();

    public DbSet<TextAnalysisRecord> TextAnalysisRecords => Set<TextAnalysisRecord>();

    public DbSet<AiModel> AiModels => Set<AiModel>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<EvaluationRun> EvaluationRuns => Set<EvaluationRun>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<ProjectReview> ProjectReviews => Set<ProjectReview>();

    public DbSet<ProjectActivity> ProjectActivities => Set<ProjectActivity>();

    public DbSet<Dataset> Datasets => Set<Dataset>();

    public DbSet<DatasetVersion> DatasetVersions => Set<DatasetVersion>();

    public DbSet<DatasetDocument> DatasetDocuments => Set<DatasetDocument>();

    public DbSet<DatasetAsset> DatasetAssets => Set<DatasetAsset>();

    public DbSet<DatasetValidationRun> DatasetValidationRuns => Set<DatasetValidationRun>();

    public DbSet<DatasetValidationIssue> DatasetValidationIssues => Set<DatasetValidationIssue>();

    public DbSet<DatasetActivity> DatasetActivities => Set<DatasetActivity>();

    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();

    public DbSet<AnalysisDocumentResult> AnalysisDocumentResults => Set<AnalysisDocumentResult>();

    public DbSet<AnalysisRunInputDocument> AnalysisRunInputs => Set<AnalysisRunInputDocument>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(ZabanLabDbContext).Assembly);

        ConfigureIdentityTableNames(builder);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyAuditStamps();

        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        ApplyAuditStamps();

        return base.SaveChanges();
    }

    private void ApplyAuditStamps()
    {
        var now = _clock?.UtcNow ?? DateTimeOffset.UtcNow;
        var actor = _currentUser?.UserId?.ToString() ?? "system";

        foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.ApplyCreationStamp(now, actor);
                    break;
                case EntityState.Modified:
                    entry.Entity.ApplyModificationStamp(now, actor);
                    break;
            }
        }
    }

    private static void ConfigureIdentityTableNames(ModelBuilder builder)
    {
        builder.Entity<ApplicationUser>().ToTable("users");
        builder.Entity<ApplicationRole>().ToTable("roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");

        // Identity key lengths live in the model, not in IdentityOptions.Stores.MaxLengthForKeys.
        // The model is then the same with or without the DI container, so migrations and
        // startup migration checks agree.
        builder.Entity<ApplicationUser>()
            .Property(user => user.UserName).HasMaxLength(256);
        builder.Entity<ApplicationUser>()
            .Property(user => user.NormalizedUserName).HasMaxLength(256);
        builder.Entity<ApplicationUser>()
            .Property(user => user.Email).HasMaxLength(256);
        builder.Entity<ApplicationUser>()
            .Property(user => user.NormalizedEmail).HasMaxLength(256);
        builder.Entity<ApplicationRole>()
            .Property(role => role.Name).HasMaxLength(256);
        builder.Entity<ApplicationRole>()
            .Property(role => role.NormalizedName).HasMaxLength(256);

        builder.Entity<IdentityUserLogin<Guid>>()
            .Property(login => login.LoginProvider).HasMaxLength(128);
        builder.Entity<IdentityUserLogin<Guid>>()
            .Property(login => login.ProviderKey).HasMaxLength(128);
        builder.Entity<IdentityUserToken<Guid>>()
            .Property(token => token.LoginProvider).HasMaxLength(128);
        builder.Entity<IdentityUserToken<Guid>>()
            .Property(token => token.Name).HasMaxLength(128);
    }
}
