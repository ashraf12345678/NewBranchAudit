using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class AuditAnswerAttachmentConfiguration : IEntityTypeConfiguration<AuditAnswerAttachment>
{
    public void Configure(EntityTypeBuilder<AuditAnswerAttachment> builder)
    {
        builder.Property(a => a.FileUrl).IsRequired().HasMaxLength(1000);

        builder.HasOne(a => a.AuditAnswer)
            .WithMany(ans => ans.Attachments)
            .HasForeignKey(a => a.AuditAnswerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class AuditCategoryScoreConfiguration : IEntityTypeConfiguration<AuditCategoryScore>
{
    public void Configure(EntityTypeBuilder<AuditCategoryScore> builder)
    {
        builder.Property(s => s.Score).HasColumnType("decimal(5,2)");

        builder.HasOne(s => s.Audit)
            .WithMany(a => a.CategoryScores)
            .HasForeignKey(s => s.AuditId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.Category)
            .WithMany()
            .HasForeignKey(s => s.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => new { s.AuditId, s.CategoryId }).IsUnique();
    }
}
