using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Domain.Modules.TextAnalysis;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class AnalysisRunConfiguration : IEntityTypeConfiguration<AnalysisRun>
{
    public void Configure(EntityTypeBuilder<AnalysisRun> builder)
    {
        builder.ToTable("analysis_runs");

        builder.HasKey(run => run.Id);

        builder.Property(run => run.ProjectId).IsRequired();
        builder.Property(run => run.DatasetId).IsRequired();
        builder.Property(run => run.DatasetVersionId).IsRequired();
        builder.Property(run => run.DatasetVersionNumber).IsRequired();
        builder.Property(run => run.ContentRevision).IsRequired();

        builder.Property(run => run.AnalysisType)
            .HasConversion<string>()
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(run => run.PipelineVersion)
            .HasMaxLength(AnalysisRun.PipelineVersionMaxLength);

        builder.Property(run => run.ServiceVersion)
            .HasMaxLength(AnalysisRun.ServiceVersionMaxLength);

        builder.Property(run => run.PythonConfigurationHash)
            .HasMaxLength(AnalysisRun.PythonConfigurationHashMaxLength);

        builder.Property(run => run.TokenizerImplementation)
            .HasMaxLength(AnalysisRun.TokenizerMetadataMaxLength);

        builder.Property(run => run.TokenizerVersion)
            .HasMaxLength(AnalysisRun.TokenizerMetadataMaxLength);

        builder.Property(run => run.TokenizerAdapterVersion)
            .HasMaxLength(AnalysisRun.TokenizerMetadataMaxLength);

        builder.Property(run => run.ConfigurationSnapshot)
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(run => run.ConfigurationHash)
            .IsRequired()
            .HasMaxLength(AnalysisRun.ConfigurationHashLength);

        builder.Property(run => run.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(run => run.InputCount).IsRequired();
        builder.Property(run => run.ProcessedCount).IsRequired().HasDefaultValue(0);
        builder.Property(run => run.FailedCount).IsRequired().HasDefaultValue(0);

        builder.Property(run => run.OutputSummary)
            .HasColumnType("jsonb");

        builder.Property(run => run.SummarySchemaVersion)
            .HasMaxLength(AnalysisRun.SummarySchemaVersionMaxLength);

        builder.Property(run => run.ErrorCode)
            .HasMaxLength(AnalysisRun.ErrorCodeMaxLength);

        builder.Property(run => run.ErrorMessage)
            .HasMaxLength(AnalysisRun.ErrorMessageMaxLength);

        builder.Property(run => run.LockedBy)
            .HasMaxLength(AnalysisRun.WorkerIdMaxLength);

        builder.Property(run => run.LockedUntilUtc);
        builder.Property(run => run.LeaseGeneration).IsRequired().HasDefaultValue(0L);
        builder.Property(run => run.AttemptCount).IsRequired().HasDefaultValue(0);
        builder.Property(run => run.StartedAtUtc);
        builder.Property(run => run.CompletedAtUtc);
        builder.Property(run => run.FailedAtUtc);

        builder.Property(run => run.CreatedBy).HasMaxLength(100);
        builder.Property(run => run.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(run => new { run.DatasetVersionId, run.CreatedAtUtc });

        // Worker polling: eligible rows are Pending, or Processing with an expired lease.
        builder.HasIndex(run => new { run.Status, run.LockedUntilUtc, run.CreatedAtUtc });

        // At most one active run per version, analysis type and configuration.
        builder.HasIndex(run => new { run.DatasetVersionId, run.AnalysisType, run.ConfigurationHash })
            .IsUnique()
            .HasFilter("\"Status\" IN ('Pending', 'Processing')")
            .HasDatabaseName("IX_analysis_runs_ActiveVersionConfiguration");

        // Project soft delete keeps analysis history. A physical project delete is blocked
        // while analysis runs exist so audit data is never cascaded away.
        builder.HasOne<ResearchProject>()
            .WithMany()
            .HasForeignKey(run => run.ProjectId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Dataset>()
            .WithMany()
            .HasForeignKey(run => run.DatasetId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<DatasetVersion>()
            .WithMany()
            .HasForeignKey(run => run.DatasetVersionId)
            .OnDelete(DeleteBehavior.Restrict);

        // Nullable so a physical user delete keeps the analysis audit record.
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(run => run.RequestedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
