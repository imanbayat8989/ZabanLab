using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class DatasetVersionConfiguration : IEntityTypeConfiguration<DatasetVersion>
{
    public void Configure(EntityTypeBuilder<DatasetVersion> builder)
    {
        builder.ToTable("dataset_versions");

        builder.HasKey(version => version.Id);

        builder.Property(version => version.DatasetId).IsRequired();
        builder.Property(version => version.VersionNumber).IsRequired();

        builder.Property(version => version.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(version => version.Description)
            .HasMaxLength(DatasetVersion.DescriptionMaxLength);

        builder.Property(version => version.Source)
            .HasMaxLength(DatasetVersion.SourceMaxLength);

        builder.Property(version => version.License)
            .HasMaxLength(DatasetVersion.LicenseMaxLength);

        builder.Property(version => version.SourceUrl)
            .HasMaxLength(DatasetVersion.SourceUrlMaxLength);

        builder.Property(version => version.Citation)
            .HasMaxLength(DatasetVersion.CitationMaxLength);

        builder.Property(version => version.ContentRevision)
            .IsRequired()
            .HasDefaultValue(1);

        builder.Property(version => version.PublishedAtUtc);
        builder.Property(version => version.PublishedByUserId);
        builder.Property(version => version.DiscardedAtUtc);

        builder.Property(version => version.CreatedBy).HasMaxLength(100);
        builder.Property(version => version.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(version => new { version.DatasetId, version.VersionNumber })
            .IsUnique();

        builder.HasIndex(version => version.DatasetId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Draft'");

        builder.HasIndex(version => new { version.DatasetId, version.Status });

        builder.HasOne<Dataset>()
            .WithMany()
            .HasForeignKey(version => version.DatasetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(version => version.PublishedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
