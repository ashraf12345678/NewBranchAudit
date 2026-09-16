using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class AuditQuestionConfiguration : IEntityTypeConfiguration<AuditQuestion>
{
    public void Configure(EntityTypeBuilder<AuditQuestion> builder)
    {
        builder.Property(q => q.Text).IsRequired().HasMaxLength(1000);
        builder.Property(q => q.Weight).HasColumnType("decimal(5,2)");

        builder.HasOne(q => q.Category)
            .WithMany(c => c.Questions)
            .HasForeignKey(q => q.CategoryId)
            .OnDelete(DeleteBehavior.Cascade);

        // Restrict عشان منمنعش حذف TicketType طالما فيه أسئلة بتشاور عليه كـ Default
        builder.HasOne(q => q.DefaultTicketType)
            .WithMany()
            .HasForeignKey(q => q.DefaultTicketTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(q => q.DefaultSeverity).HasConversion<string>().HasMaxLength(20);
    }
}
