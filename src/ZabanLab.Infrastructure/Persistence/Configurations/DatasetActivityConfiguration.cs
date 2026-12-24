using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Datasets;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class DatasetActivityConfiguration : IEntityTypeConfiguration<DatasetActivity>
{
    public void Configure(EntityTypeBuilder<DatasetActivity> builder)
    {
        builder.ToTable("dataset_activities");

        builder.HasKey(activity => activity.Id);

        builder.Property(activity => activity.DatasetId).IsRequired();
        builder.Property(activity => activity.ActorUserId);

        builder.Property(activity => activity.Type)
            .HasConversion<string>()
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(activity => activity.Summary)
            .IsRequired()
            .HasMaxLength(DatasetActivity.SummaryMaxLength);

        builder.Property(activity => activity.CreatedAtUtc).IsRequired();

        builder.HasIndex(activity => new { activity.DatasetId, activity.CreatedAtUtc });

        builder.HasOne<Dataset>()
            .WithMany()
            .HasForeignKey(activity => activity.DatasetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(activity => activity.ActorUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
