using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class TicketTypeConfiguration : IEntityTypeConfiguration<TicketType>
{
    public void Configure(EntityTypeBuilder<TicketType> builder)
    {
        builder.Property(t => t.Name).IsRequired().HasMaxLength(200);
        builder.HasIndex(t => t.Name).IsUnique();
    }
}

public class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> builder)
    {
        builder.Property(t => t.CreatedById).IsRequired().HasMaxLength(450);
        builder.Property(t => t.AssignedToUserId).HasMaxLength(450);
        builder.Property(t => t.ClosedById).HasMaxLength(450);
        builder.Property(t => t.Description).HasMaxLength(2000);
        builder.Property(t => t.ResolutionNotes).HasMaxLength(2000);

        builder.Property(t => t.Severity).HasConversion<string>().HasMaxLength(20);
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasOne(t => t.TicketType)
            .WithMany(tt => tt.Tickets)
            .HasForeignKey(t => t.TicketTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.Branch)
            .WithMany(b => b.Tickets)
            .HasForeignKey(t => t.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        // العلاقة الحقيقية 1-to-0/1 مع AuditAnswer: الـ FK هنا هو مصدر الحقيقة.
        // AuditAnswer.GeneratedTicketId (متجاهل في AuditAnswerConfiguration) هو نفس العلاقة من الاتجاه التاني.
        builder.HasOne(t => t.SourceAuditAnswer)
            .WithOne(a => a.GeneratedTicket)
            .HasForeignKey<Ticket>(t => t.SourceAuditAnswerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => new { t.BranchId, t.Status });
    }
}

public class TicketStatusLogConfiguration : IEntityTypeConfiguration<TicketStatusLog>
{
    public void Configure(EntityTypeBuilder<TicketStatusLog> builder)
    {
        builder.Property(l => l.ChangedById).HasMaxLength(450);
        builder.Property(l => l.Notes).HasMaxLength(2000);
        builder.Property(l => l.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasOne(l => l.Ticket)
            .WithMany(t => t.StatusLogs)
            .HasForeignKey(l => l.TicketId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => l.TicketId);
    }
}

/// <summary>Evidence photos attached on Close (2026-09-15) — same shape as AuditAnswerAttachmentConfiguration.</summary>
public class TicketAttachmentConfiguration : IEntityTypeConfiguration<TicketAttachment>
{
    public void Configure(EntityTypeBuilder<TicketAttachment> builder)
    {
        builder.Property(a => a.FileUrl).IsRequired().HasMaxLength(1000);

        builder.HasOne(a => a.Ticket)
            .WithMany(t => t.Attachments)
            .HasForeignKey(a => a.TicketId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(a => a.TicketId);
    }
}
