using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class DatasetAssetConfiguration : IEntityTypeConfiguration<DatasetAsset>
{
    public void Configure(EntityTypeBuilder<DatasetAsset> builder)
    {
        builder.ToTable("dataset_assets");

        builder.HasKey(asset => asset.Id);

        builder.Property(asset => asset.DatasetVersionId).IsRequired();

        builder.Property(asset => asset.AssetType)
            .HasConversion<string>()
            .HasMaxLength(30)
            .IsRequired();

        builder.Property(asset => asset.FileName)
            .IsRequired()
            .HasMaxLength(DatasetAsset.FileNameMaxLength);

        builder.Property(asset => asset.ContentType)
            .IsRequired()
            .HasMaxLength(DatasetAsset.ContentTypeMaxLength);

        builder.Property(asset => asset.SizeBytes).IsRequired();

        builder.Property(asset => asset.Sha256Hash)
            .IsRequired()
            .HasMaxLength(DatasetAsset.Sha256HashLength);

        builder.Property(asset => asset.StorageProvider)
            .IsRequired()
            .HasMaxLength(DatasetAsset.StorageProviderMaxLength);

        builder.Property(asset => asset.StorageKey)
            .IsRequired()
            .HasMaxLength(DatasetAsset.StorageKeyMaxLength);

        builder.Property(asset => asset.CreatedBy).HasMaxLength(100);
        builder.Property(asset => asset.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(asset => new { asset.DatasetVersionId, asset.CreatedAtUtc });
        builder.HasIndex(asset => new { asset.StorageProvider, asset.StorageKey })
            .IsUnique();

        builder.HasOne<DatasetVersion>()
            .WithMany()
            .HasForeignKey(asset => asset.DatasetVersionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
