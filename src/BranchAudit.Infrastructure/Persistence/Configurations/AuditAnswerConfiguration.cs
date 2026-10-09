using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class AuditAnswerConfiguration : IEntityTypeConfiguration<AuditAnswer>
{
    public void Configure(EntityTypeBuilder<AuditAnswer> builder)
    {
        builder.Property(a => a.Notes).HasMaxLength(1000);

        // 2026-10-01: "تم التصحيح في الموقع" — صفوف الإجابات القديمة بتاخد false.
        builder.Property(a => a.CorrectedOnSite).HasDefaultValue(false);
        builder.Property(a => a.CorrectionNote).HasMaxLength(500);

        // 2026-10-09: خصم سؤال العدّاد وقت الإرسال — null للصفوف القديمة (القاعدة القديمة).
        builder.Property(a => a.CountDeduction).HasColumnType("decimal(9,2)");

        builder.HasOne(a => a.Audit)
            .WithMany(au => au.Answers)
            .HasForeignKey(a => a.AuditId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(a => a.Question)
            .WithMany(q => q.Answers)
            .HasForeignKey(a => a.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        // GeneratedTicketId مش عمود حقيقي في الداتابيز - العلاقة الفعلية
        // متعرفة من ناحية Ticket.SourceAuditAnswerId (شوف TicketConfiguration).
        // هنا بنسيبها كـ property تانوية بتتحدث في الكود وقت الحفظ.
        builder.Ignore(a => a.GeneratedTicketId);

        // مهم جدًا لأداء حساب OccurrenceCount اللي بيحصل مع كل Submit
        builder.HasIndex(a => new { a.QuestionId, a.IsChecked });
    }
}
