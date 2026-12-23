using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class ProjectMemberConfiguration : IEntityTypeConfiguration<ProjectMember>
{
    public void Configure(EntityTypeBuilder<ProjectMember> builder)
    {
        builder.ToTable("project_members");

        builder.HasKey(member => member.Id);

        builder.Property(member => member.ProjectId).IsRequired();
        builder.Property(member => member.UserId).IsRequired();

        builder.Property(member => member.Role)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(member => member.CreatedBy).HasMaxLength(100);
        builder.Property(member => member.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(member => new { member.ProjectId, member.UserId }).IsUnique();
        builder.HasIndex(member => member.UserId);

        builder.HasOne<ResearchProject>()
            .WithMany()
            .HasForeignKey(member => member.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(member => member.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
