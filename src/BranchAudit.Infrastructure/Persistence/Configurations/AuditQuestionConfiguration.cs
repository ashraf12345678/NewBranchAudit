using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class AuditQuestionConfiguration : IEntityTypeConfiguration<AuditQuestion>
{
    public void Configure(EntityTypeBuilder<AuditQuestion> builder)
    {
        builder.Property(q => q.Text).IsRequired().HasMaxLength(1000);
        builder.Property(q => q.TextEn).HasMaxLength(1000);
        builder.Property(q => q.Weight).HasColumnType("decimal(5,2)");
        // HasDefaultValue صريح ضروري هنا — من غيرها EF Core بيولّد defaultValue: "" (مش
        // "YesNo") في الـ migration لعمود enum-as-string جديد، وده كان هيكسر كل سؤال قديم
        // (القيمة المخزّنة هتبقى "" مش "YesNo"، ومحاولة تحويلها رجوع لـ enum وقت القراءة كانت
        // هتفشل). اتأكد إن أي migration تتولد من هنا فاضلة بتحط "YesNo" صراحة، مش فاضية.
        builder.Property(q => q.QuestionType).HasConversion<string>().HasMaxLength(20).HasDefaultValue(QuestionType.YesNo);
        builder.Property(q => q.PointsPerUnit).HasColumnType("decimal(5,2)");
        builder.Property(q => q.MaxDeduction).HasColumnType("decimal(5,2)");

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
