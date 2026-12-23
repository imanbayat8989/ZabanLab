using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ZabanLab.Domain.Modules.Projects;
using ZabanLab.Infrastructure.Identity;

namespace ZabanLab.Infrastructure.Persistence.Configurations;

internal sealed class ProjectReviewConfiguration : IEntityTypeConfiguration<ProjectReview>
{
    public void Configure(EntityTypeBuilder<ProjectReview> builder)
    {
        builder.ToTable("project_reviews");

        builder.HasKey(review => review.Id);

        builder.Property(review => review.ProjectId).IsRequired();
        builder.Property(review => review.Round).IsRequired();
        builder.Property(review => review.ReviewerUserId).IsRequired();
        builder.Property(review => review.RequestedByUserId).IsRequired();

        builder.Property(review => review.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(review => review.Comment)
            .HasMaxLength(ProjectReview.CommentMaxLength);

        builder.Property(review => review.DecidedAtUtc);

        builder.Property(review => review.CreatedBy).HasMaxLength(100);
        builder.Property(review => review.UpdatedBy).HasMaxLength(100);

        builder.HasIndex(review => new { review.ProjectId, review.Round, review.ReviewerUserId })
            .IsUnique();

        builder.HasIndex(review => new { review.ReviewerUserId, review.Status });
        builder.HasIndex(review => new { review.ProjectId, review.Round });

        builder.HasOne<ResearchProject>()
            .WithMany()
            .HasForeignKey(review => review.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(review => review.ReviewerUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(review => review.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
