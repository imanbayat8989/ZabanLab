using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class AnalysisRunInputDocumentConfiguration
    : IEntityTypeConfiguration<AnalysisRunInputDocument>
{
    public void Configure(EntityTypeBuilder<AnalysisRunInputDocument> builder)
    {
        builder.ToTable("analysis_run_inputs");

        builder.HasKey(input => new { input.AnalysisRunId, input.DocumentOrder });

        builder.Property(input => input.AnalysisRunId).IsRequired();
        builder.Property(input => input.DatasetDocumentId).IsRequired();
        builder.Property(input => input.DocumentOrder).IsRequired();

        builder.Property(input => input.TextHash)
            .IsRequired()
            .HasMaxLength(AnalysisRunInputDocument.TextHashLength);

        builder.HasIndex(input => new { input.AnalysisRunId, input.DatasetDocumentId })
            .IsUnique();

        builder.HasOne<AnalysisRun>()
            .WithMany()
            .HasForeignKey(input => input.AnalysisRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
