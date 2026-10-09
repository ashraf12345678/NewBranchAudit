using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

public class TicketTypeConfiguration : IEntityTypeConfiguration<TicketType>
{
    public void Configure(EntityTypeBuilder<TicketType> builder)
    {
        builder.Property(t => t.Name).IsRequired().HasMaxLength(200);
        builder.Property(t => t.NameEn).HasMaxLength(200);
        builder.HasIndex(t => t.Name).IsUnique();

        // 2026-10-08: «نوع صيانة» — one type at most (same pattern as Department.IsMaintenance).
        builder.Property(t => t.IsMaintenance).HasDefaultValue(false);
        builder.HasIndex(t => t.IsMaintenance).IsUnique().HasFilter("[IsMaintenance] = 1")
            .HasDatabaseName("IX_TicketTypes_OneMaintenance");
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

        // 2026-09-16: optional department (team) routing — see Ticket.AssignedToDepartmentId.
        builder.HasOne(t => t.AssignedToDepartment)
            .WithMany()
            .HasForeignKey(t => t.AssignedToDepartmentId)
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

        // 2026-09-19: NOT NULL, backfilled to Resolution for every existing row — attaching a
        // photo at ticket-creation time didn't exist as a code path before this, so every
        // attachment on disk today really is a resolution photo. HasDefaultValue both backfills
        // existing rows via the migration and becomes the column's SQL default going forward
        // (harmless — every insert path sets Purpose explicitly regardless).
        builder.Property(a => a.Purpose)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(AttachmentPurpose.Resolution);

        builder.HasOne(a => a.Ticket)
            .WithMany(t => t.Attachments)
            .HasForeignKey(a => a.TicketId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(a => a.TicketId);
    }
}

/// <summary>Departments (teams) a ticket can be routed to — see Department.cs. 2026-09-16.</summary>
public class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.Property(d => d.Name).IsRequired().HasMaxLength(200);
        builder.Property(d => d.NameEn).HasMaxLength(200);
        builder.HasIndex(d => d.Name).IsUnique();
        // 2026-10-06 (maintenance phase 1): existing rows get 0; the migration's data step sets it for «الصيانة».
        builder.Property(d => d.IsMaintenance).HasDefaultValue(false);

        // 2026-10-07: «دور القسم في النظام» — departments are never looked up by name anymore. One
        // department per flag (filtered unique indexes), one flag per department (CHECK). SystemRole is computed.
        builder.Property(d => d.IsOperations).HasDefaultValue(false);
        builder.Property(d => d.IsQuality).HasDefaultValue(false);
        builder.Ignore(d => d.SystemRole);
        builder.HasIndex(d => d.IsMaintenance).IsUnique().HasFilter("[IsMaintenance] = 1")
            .HasDatabaseName("IX_Departments_OneMaintenance");
        builder.HasIndex(d => d.IsOperations).IsUnique().HasFilter("[IsOperations] = 1")
            .HasDatabaseName("IX_Departments_OneOperations");
        builder.HasIndex(d => d.IsQuality).IsUnique().HasFilter("[IsQuality] = 1")
            .HasDatabaseName("IX_Departments_OneQuality");
        builder.ToTable(t => t.HasCheckConstraint("CK_Departments_OneSystemRole",
            "CAST([IsMaintenance] AS int) + CAST([IsOperations] AS int) + CAST([IsQuality] AS int) <= 1"));
    }
}

/// <summary>Invoices submitted on ticket resolution — see Invoice.cs and Ticket.RequiredInvoice. 2026-09-19.</summary>
public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        // decimal(18,2) — standard money precision, distinct from the decimal(5,2) used
        // elsewhere in this codebase for 0-100 score/weight percentages (AuditConfiguration,
        // AuditQuestionConfiguration, AuditAnswerAttachmentConfiguration).
        builder.Property(i => i.Amount).HasColumnType("decimal(18,2)");
        builder.Property(i => i.ImageUrl).IsRequired().HasMaxLength(1000);
        builder.Property(i => i.CreatedById).IsRequired().HasMaxLength(450);

        builder.HasOne(i => i.Ticket)
            .WithMany(t => t.Invoices)
            .HasForeignKey(i => i.TicketId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(i => i.TicketId);

        // 2026-10-06 (maintenance phase 2): the same table holds maintenance invoices — see Invoice.cs.
        // Status: Approved is the zero value, so the AddColumn default backfills every old row as Approved
        // (the migration also runs an explicit UPDATE) and the old resolve form keeps writing Approved rows.
        builder.Property(i => i.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(InvoiceStatus.Approved);
        builder.Property(i => i.InvoiceNumber).HasMaxLength(50);
        builder.Property(i => i.PreTaxAmount).HasColumnType("decimal(18,2)");
        builder.Property(i => i.VatAmount).HasColumnType("decimal(18,2)");
        builder.Property(i => i.VariancePercent).HasColumnType("decimal(9,2)");
        builder.Property(i => i.VarianceReason).HasMaxLength(1000);
        builder.Property(i => i.RejectionReason).HasMaxLength(1000);
        builder.Property(i => i.ApprovedById).HasMaxLength(450);
        builder.Property(i => i.PaidById).HasMaxLength(450);

        // Restrict everywhere: Tickets → Invoices already cascades, a second cascade path is rejected by SQL Server.
        builder.HasOne(i => i.WorkOrder).WithMany(w => w.Invoices).HasForeignKey(i => i.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(i => i.Quotation).WithMany().HasForeignKey(i => i.QuotationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(i => i.Supplier).WithMany().HasForeignKey(i => i.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BranchAudit.Infrastructure.Identity.ApplicationUser>().WithMany().HasForeignKey(i => i.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BranchAudit.Infrastructure.Identity.ApplicationUser>().WithMany().HasForeignKey(i => i.PaidById).OnDelete(DeleteBehavior.Restrict);

        // One invoice number per supplier (case-insensitive under the default collation).
        builder.HasIndex(i => new { i.SupplierId, i.InvoiceNumber })
            .IsUnique()
            .HasFilter("[SupplierId] IS NOT NULL AND [InvoiceNumber] IS NOT NULL");
        builder.HasIndex(i => i.Status);
    }
}
