using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class DatasetValidationRunConfiguration : IEntityTypeConfiguration<DatasetValidationRun>
{
    public void Configure(EntityTypeBuilder<DatasetValidationRun> builder)
    {
        builder.ToTable("dataset_validation_runs");

        builder.HasKey(run => run.Id);

        builder.Property(run => run.DatasetVersionId).IsRequired();
        builder.Property(run => run.RunNumber).IsRequired();

        builder.Property(run => run.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(run => run.ContentRevision).IsRequired();
        builder.Property(run => run.DocumentCount).IsRequired();
        builder.Property(run => run.AssetCount).IsRequired();
        builder.Property(run => run.TotalCharacterCount).IsRequired();
        builder.Property(run => run.ErrorCount).IsRequired();
        builder.Property(run => run.WarningCount).IsRequired();
        builder.Property(run => run.IsTruncated).IsRequired();
        builder.Property(run => run.RunAtUtc).IsRequired();
        builder.Property(run => run.RunByUserId).IsRequired();

        builder.HasIndex(run => new { run.DatasetVersionId, run.RunNumber })
            .IsUnique();

        builder.HasIndex(run => new { run.DatasetVersionId, run.RunAtUtc });

        builder.HasOne<DatasetVersion>()
            .WithMany()
            .HasForeignKey(run => run.DatasetVersionId)
            .OnDelete(DeleteBehavior.Cascade);

        // RunByUserId is non-nullable in the domain, so user deletion must not cascade
        // or null historical validation runs. Restrict keeps the audit record intact.
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(run => run.RunByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
