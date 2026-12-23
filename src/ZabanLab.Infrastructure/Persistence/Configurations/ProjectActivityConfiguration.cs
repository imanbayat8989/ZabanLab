using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class ProjectActivityConfiguration : IEntityTypeConfiguration<ProjectActivity>
{
    public void Configure(EntityTypeBuilder<ProjectActivity> builder)
    {
        builder.ToTable("project_activities");

        builder.HasKey(activity => activity.Id);

        builder.Property(activity => activity.ProjectId).IsRequired();
        builder.Property(activity => activity.ActorUserId);

        builder.Property(activity => activity.Type)
            .HasConversion<string>()
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(activity => activity.Summary)
            .IsRequired()
            .HasMaxLength(ProjectActivity.SummaryMaxLength);

        builder.Property(activity => activity.CreatedAtUtc).IsRequired();

        builder.HasIndex(activity => new { activity.ProjectId, activity.CreatedAtUtc });

        builder.HasOne<ResearchProject>()
            .WithMany()
            .HasForeignKey(activity => activity.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(activity => activity.ActorUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
