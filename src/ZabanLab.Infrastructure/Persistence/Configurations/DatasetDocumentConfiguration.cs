using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class DatasetDocumentConfiguration : IEntityTypeConfiguration<DatasetDocument>
{
    public void Configure(EntityTypeBuilder<DatasetDocument> builder)
    {
        builder.ToTable("dataset_documents");

        builder.HasKey(document => document.Id);

        builder.Property(document => document.DatasetVersionId).IsRequired();

        builder.Property(document => document.ExternalId)
            .HasMaxLength(DatasetDocument.ExternalIdMaxLength);

        builder.Property(document => document.Title)
            .HasMaxLength(DatasetDocument.TitleMaxLength);

        builder.Property(document => document.Text)
            .HasColumnName("Text")
            .HasColumnType("text")
            .IsRequired();

        builder.Property(document => document.CharacterCount).IsRequired();

        builder.Property(document => document.TextHash)
            .IsRequired()
            .HasMaxLength(DatasetDocument.TextHashLength);

        builder.Property(document => document.CreatedBy).HasMaxLength(100);
        builder.Property(document => document.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(document => new { document.DatasetVersionId, document.ExternalId })
            .IsUnique()
            .HasFilter("\"ExternalId\" IS NOT NULL");

        builder.HasIndex(document => new { document.DatasetVersionId, document.TextHash });
        builder.HasIndex(document => new { document.DatasetVersionId, document.CreatedAtUtc });

        builder.HasOne<DatasetVersion>()
            .WithMany()
            .HasForeignKey(document => document.DatasetVersionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
