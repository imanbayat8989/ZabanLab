using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class ResearchProjectConfiguration : IEntityTypeConfiguration<ResearchProject>
{
    public void Configure(EntityTypeBuilder<ResearchProject> builder)
    {
        builder.ToTable("research_projects");

        builder.HasKey(project => project.Id);

        builder.Property(project => project.Name)
            .IsRequired()
            .HasMaxLength(ResearchProject.NameMaxLength);

        builder.Property(project => project.Description)
            .HasMaxLength(ResearchProject.DescriptionMaxLength);

        builder.Property(project => project.Objectives)
            .HasMaxLength(ResearchProject.ObjectivesMaxLength);

        builder.Property(project => project.Methodology)
            .HasMaxLength(ResearchProject.MethodologyMaxLength);

        builder.Property(project => project.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(project => project.ReviewRound)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(project => project.IsDeleted)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(project => project.DeletedAtUtc);

        builder.Property(project => project.DeletedByUserId);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(project => project.DeletedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Property(project => project.CreatedBy).HasMaxLength(100);
        builder.Property(project => project.UpdatedBy).HasMaxLength(100);

        // One title per owner among projects that are not deleted. A soft-deleted project
        // releases its name, so the owner can reuse it.
        builder.HasIndex(project => new { project.OwnerId, project.Name })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.HasIndex(project => project.Status);
        builder.HasIndex(project => new { project.IsDeleted, project.OwnerId });

        // Soft-deleted projects are hidden from all normal reads. Only administrator audit
        // repository methods use IgnoreQueryFilters().
        builder.HasQueryFilter(project => !project.IsDeleted);
    }
}
