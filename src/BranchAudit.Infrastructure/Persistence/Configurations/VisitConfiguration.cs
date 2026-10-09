using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

/// <summary>Scheduled supervisor visits — see Visit.cs. Renamed from ScheduledVisit and gained
/// TemplateId 2026-09-19.</summary>
public class VisitConfiguration : IEntityTypeConfiguration<Visit>
{
    public void Configure(EntityTypeBuilder<Visit> builder)
    {
        builder.Property(v => v.SupervisorId).IsRequired().HasMaxLength(450);
        builder.Property(v => v.CreatedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(v => v.RecurrenceType).HasConversion<string>().HasMaxLength(20);
        builder.Property(v => v.CancelledByUserId).HasMaxLength(450);

        // زي Ticket.AssignedToDepartment — علاقات باتجاه واحد بس (من غير navigation collections
        // على Branch/AuditTemplate)، مفيش داعي نلمس الكيانات دي عشانها.
        builder.HasOne(v => v.Branch)
            .WithMany()
            .HasForeignKey(v => v.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(v => v.Template)
            .WithMany()
            .HasForeignKey(v => v.TemplateId)
            .OnDelete(DeleteBehavior.Restrict);

        // كل Audit يقدر يكمّل زيارة واحدة بس — index فريد جزئي (بس لما AuditId مش null) بدل ما
        // نعتمد على SubmitAuditCommandHandler وحده إنه يمنع تكرارها.
        builder.HasOne(v => v.Audit)
            .WithMany()
            .HasForeignKey(v => v.AuditId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => v.AuditId).IsUnique().HasFilter("[AuditId] IS NOT NULL");

        builder.HasIndex(v => new { v.SupervisorId, v.ScheduledDate });
        builder.HasIndex(v => v.BranchId);

        // بيستخدمها IVisitRecurrenceService.TopUpRecurringVisitsAsync للتجميع حسب مجموعة التكرار.
        builder.HasIndex(v => v.RecurrenceGroupId);
    }
}
