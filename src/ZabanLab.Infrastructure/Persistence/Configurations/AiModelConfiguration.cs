using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.AiModels;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class AiModelConfiguration : IEntityTypeConfiguration<AiModel>
{
    public void Configure(EntityTypeBuilder<AiModel> builder)
    {
        builder.ToTable("ai_models");

        builder.HasKey(model => model.Id);

        builder.Property(model => model.Name)
            .IsRequired()
            .HasMaxLength(AiModel.NameMaxLength);

        builder.Property(model => model.Provider)
            .IsRequired()
            .HasMaxLength(AiModel.ProviderMaxLength);

        builder.Property(model => model.Version)
            .IsRequired()
            .HasMaxLength(AiModel.VersionMaxLength);

        builder.Property(model => model.Description).HasMaxLength(1000);

        builder.Property(model => model.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.HasIndex(model => new { model.Name, model.Version }).IsUnique();
    }
}
