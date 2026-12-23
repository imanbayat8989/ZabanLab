using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.AiModels;
using ZabanLab.Domain.Modules.Evaluation;
using ZabanLab.Domain.Modules.Projects;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class EvaluationRunConfiguration : IEntityTypeConfiguration<EvaluationRun>
{
    public void Configure(EntityTypeBuilder<EvaluationRun> builder)
    {
        builder.ToTable("evaluation_runs");

        builder.HasKey(run => run.Id);

        builder.Property(run => run.DatasetName)
            .IsRequired()
            .HasMaxLength(EvaluationRun.DatasetNameMaxLength);

        builder.Property(run => run.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(run => run.Precision).HasPrecision(5, 4);
        builder.Property(run => run.Recall).HasPrecision(5, 4);
        builder.Property(run => run.F1Score).HasPrecision(5, 4);
        builder.Property(run => run.FailureReason).HasMaxLength(1000);

        builder.HasOne<AiModel>()
            .WithMany()
            .HasForeignKey(run => run.AiModelId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ResearchProject>()
            .WithMany()
            .HasForeignKey(run => run.ProjectId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(run => run.AiModelId);
        builder.HasIndex(run => run.ProjectId);
    }
}
