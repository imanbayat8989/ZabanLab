using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.AiModels;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class TextAnalysisRecordConfiguration : IEntityTypeConfiguration<TextAnalysisRecord>
{
    public void Configure(EntityTypeBuilder<TextAnalysisRecord> builder)
    {
        builder.ToTable("text_analysis_records");

        builder.HasKey(record => record.Id);

        builder.Property(record => record.Content)
            .IsRequired()
            .HasMaxLength(TextAnalysisRecord.ContentMaxLength);

        builder.Property(record => record.AnalysisType)
            .HasConversion<string>()
            .HasMaxLength(30)
            .IsRequired();

        builder.Property(record => record.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(record => record.Label).HasMaxLength(100);
        builder.Property(record => record.Confidence).HasPrecision(5, 4);
        builder.Property(record => record.FailureReason).HasMaxLength(1000);

        builder.HasOne<ResearchProject>()
            .WithMany()
            .HasForeignKey(record => record.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<AiModel>()
            .WithMany()
            .HasForeignKey(record => record.AiModelId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(record => record.ProjectId);
        builder.HasIndex(record => record.Status);
    }
}
