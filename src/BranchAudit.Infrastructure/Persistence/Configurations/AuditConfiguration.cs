using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class AuditConfiguration : IEntityTypeConfiguration<Audit>
{
    public void Configure(EntityTypeBuilder<Audit> builder)
    {
        builder.Property(a => a.SupervisorId).IsRequired().HasMaxLength(450);
        builder.Property(a => a.TotalScore).HasColumnType("decimal(5,2)");

        builder.HasOne(a => a.Template)
            .WithMany(t => t.Audits)
            .HasForeignKey(a => a.TemplateId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(a => a.Branch)
            .WithMany(b => b.Audits)
            .HasForeignKey(a => a.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        // بحث سريع عن كل زيارات فرع معين، وأحدث زيارة لكل مشرف
        builder.HasIndex(a => new { a.BranchId, a.SubmittedAt });
        builder.HasIndex(a => a.SupervisorId);
    }
}
