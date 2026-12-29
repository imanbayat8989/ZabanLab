using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.TextAnalysis;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class AnalysisDocumentResultConfiguration : IEntityTypeConfiguration<AnalysisDocumentResult>
{
    public void Configure(EntityTypeBuilder<AnalysisDocumentResult> builder)
    {
        builder.ToTable("analysis_document_results");

        builder.HasKey(result => result.Id);

        builder.Property(result => result.AnalysisRunId).IsRequired();
        builder.Property(result => result.DatasetDocumentId).IsRequired();

        builder.Property(result => result.ExternalId)
            .HasMaxLength(AnalysisDocumentResult.ExternalIdMaxLength);

        builder.Property(result => result.TextHash)
            .IsRequired()
            .HasMaxLength(AnalysisDocumentResult.TextHashLength);

        builder.Property(result => result.DocumentOrder).IsRequired();

        builder.Property(result => result.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(result => result.ErrorCode)
            .HasMaxLength(AnalysisDocumentResult.ErrorCodeMaxLength);

        builder.Property(result => result.ErrorMessage)
            .HasMaxLength(AnalysisDocumentResult.ErrorMessageMaxLength);

        builder.Property(result => result.RawCharacterCount).IsRequired();
        builder.Property(result => result.RawCharacterCountWithoutWhitespace).IsRequired();
        builder.Property(result => result.RawUtf8ByteCount).IsRequired();
        builder.Property(result => result.NormalizedCharacterCount).IsRequired();
        builder.Property(result => result.NormalizedCharacterCountWithoutWhitespace).IsRequired();
        builder.Property(result => result.NormalizedUtf8ByteCount).IsRequired();
        builder.Property(result => result.LineCount).IsRequired();
        builder.Property(result => result.SentenceCount).IsRequired();
        builder.Property(result => result.TokenCount).IsRequired();
        builder.Property(result => result.WordTokenCount).IsRequired();
        builder.Property(result => result.UniqueTokenCount).IsRequired();
        builder.Property(result => result.UniqueWordCount).IsRequired();
        builder.Property(result => result.AverageWordLength);
        builder.Property(result => result.PunctuationTokenCount).IsRequired();
        builder.Property(result => result.NumberTokenCount).IsRequired();
        builder.Property(result => result.UrlTokenCount).IsRequired();
        builder.Property(result => result.EmailTokenCount).IsRequired();
        builder.Property(result => result.MentionTokenCount).IsRequired();
        builder.Property(result => result.HashtagTokenCount).IsRequired();
        builder.Property(result => result.EmojiTokenCount).IsRequired();
        builder.Property(result => result.SymbolTokenCount).IsRequired();
        builder.Property(result => result.ZwnjCount).IsRequired();
        builder.Property(result => result.DigitCount).IsRequired();

        // Repeated or reclaimed worker execution upserts by (run, document), never duplicates.
        builder.HasIndex(result => new { result.AnalysisRunId, result.DatasetDocumentId })
            .IsUnique();

        // One result per input order, and deterministic paging order.
        builder.HasIndex(result => new { result.AnalysisRunId, result.DocumentOrder })
            .IsUnique();

        builder.HasOne<AnalysisRun>()
            .WithMany()
            .HasForeignKey(result => result.AnalysisRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
