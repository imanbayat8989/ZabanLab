using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Projects;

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

        builder.Property(project => project.CreatedBy).HasMaxLength(100);
        builder.Property(project => project.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(project => new { project.OwnerId, project.Name }).IsUnique();
        builder.HasIndex(project => project.Status);
    }
}
