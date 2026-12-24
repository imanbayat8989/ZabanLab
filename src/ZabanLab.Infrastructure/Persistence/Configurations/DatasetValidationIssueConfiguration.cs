using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class DatasetValidationIssueConfiguration : IEntityTypeConfiguration<DatasetValidationIssue>
{
    public void Configure(EntityTypeBuilder<DatasetValidationIssue> builder)
    {
        builder.ToTable("dataset_validation_issues");

        builder.HasKey(issue => issue.Id);

        builder.Property(issue => issue.ValidationRunId).IsRequired();

        builder.Property(issue => issue.Severity)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(issue => issue.Code)
            .IsRequired()
            .HasMaxLength(DatasetValidationIssue.CodeMaxLength);

        builder.Property(issue => issue.Message)
            .IsRequired()
            .HasMaxLength(DatasetValidationIssue.MessageMaxLength);

        builder.Property(issue => issue.DocumentId);
        builder.Property(issue => issue.AssetId);

        builder.HasIndex(issue => issue.ValidationRunId);

        builder.HasOne<DatasetValidationRun>()
            .WithMany()
            .HasForeignKey(issue => issue.ValidationRunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
