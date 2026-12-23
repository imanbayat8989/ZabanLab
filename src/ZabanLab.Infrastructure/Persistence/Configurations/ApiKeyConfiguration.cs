using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.ApiKeys;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.ToTable("api_keys");

        builder.HasKey(key => key.Id);

        builder.Property(key => key.Name)
            .IsRequired()
            .HasMaxLength(ApiKey.NameMaxLength);

        builder.Property(key => key.Prefix)
            .IsRequired()
            .HasMaxLength(24);

        builder.Property(key => key.HashedKey)
            .IsRequired()
            .HasMaxLength(256);

        builder.HasIndex(key => key.HashedKey).IsUnique();
        builder.HasIndex(key => key.OwnerId);
    }
}
