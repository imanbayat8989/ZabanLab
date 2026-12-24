using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class DatasetConfiguration : IEntityTypeConfiguration<Dataset>
{
    public void Configure(EntityTypeBuilder<Dataset> builder)
    {
        builder.ToTable("datasets");

        builder.HasKey(dataset => dataset.Id);

        builder.Property(dataset => dataset.ProjectId).IsRequired();

        builder.Property(dataset => dataset.Name)
            .IsRequired()
            .HasMaxLength(Dataset.NameMaxLength);

        builder.Property(dataset => dataset.Description)
            .HasMaxLength(Dataset.DescriptionMaxLength);

        builder.Property(dataset => dataset.LanguageCode)
            .IsRequired()
            .HasMaxLength(Dataset.LanguageCodeMaxLength)
            .HasDefaultValue(Dataset.DefaultLanguageCode);

        builder.Property(dataset => dataset.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(dataset => dataset.LatestVersionNumber)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(dataset => dataset.IsDeleted)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(dataset => dataset.DeletedAtUtc);
        builder.Property(dataset => dataset.DeletedByUserId);

        builder.Property(dataset => dataset.CreatedBy).HasMaxLength(100);
        builder.Property(dataset => dataset.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(dataset => new { dataset.ProjectId, dataset.Name })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasIndex(dataset => new { dataset.ProjectId, dataset.Status });
        builder.HasIndex(dataset => new { dataset.IsDeleted, dataset.DeletedAtUtc });

        builder.HasQueryFilter(dataset => !dataset.IsDeleted);

        builder.HasOne<ResearchProject>()
            .WithMany()
            .HasForeignKey(dataset => dataset.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(dataset => dataset.DeletedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
