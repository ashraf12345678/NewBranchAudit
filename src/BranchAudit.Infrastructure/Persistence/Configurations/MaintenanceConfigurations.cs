using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-10-06: Maintenance module («الصيانة»), phase 1 — migration AddMaintenanceFoundation.
// Conventions: enums as strings with the zero value as an explicit default (rule 5), money decimal(18,2),
// user ids nvarchar(450) with a Restrict FK to AspNetUsers and no navigation (same as WorkTask).

internal static class MaintenanceSeed
{
    /// <summary>Fixed timestamp for HasData rows (seed data must be constant).</summary>
    public static readonly DateTime At = new(2026, 10, 6, 0, 0, 0, DateTimeKind.Utc);
}

public class MaintenanceCategoryConfiguration : IEntityTypeConfiguration<MaintenanceCategory>
{
    public void Configure(EntityTypeBuilder<MaintenanceCategory> builder)
    {
        builder.ToTable("MaintenanceCategories");
        builder.Property(c => c.Name).IsRequired().HasMaxLength(100);
        builder.Property(c => c.NameEn).HasMaxLength(100);
        builder.Property(c => c.Icon).HasMaxLength(50);
        builder.HasIndex(c => c.Name).IsUnique();

        builder.HasData(
            new MaintenanceCategory { Id = 1, Name = "تبريد", NameEn = "Refrigeration", Icon = "snowflake", SortOrder = 1, CreatedAt = MaintenanceSeed.At },
            new MaintenanceCategory { Id = 2, Name = "ماكينات القهوة", NameEn = "Coffee machines", Icon = "coffee", SortOrder = 2, CreatedAt = MaintenanceSeed.At },
            new MaintenanceCategory { Id = 3, Name = "نجارة ودهانات", NameEn = "Carpentry & painting", Icon = "paint-roller", SortOrder = 3, CreatedAt = MaintenanceSeed.At },
            new MaintenanceCategory { Id = 4, Name = "كهرباء", NameEn = "Electrical", Icon = "zap", SortOrder = 4, CreatedAt = MaintenanceSeed.At },
            new MaintenanceCategory { Id = 5, Name = "معدات مطبخ", NameEn = "Kitchen equipment", Icon = "flame", SortOrder = 5, CreatedAt = MaintenanceSeed.At },
            new MaintenanceCategory { Id = 6, Name = "سباكة", NameEn = "Plumbing", Icon = "droplet", SortOrder = 6, CreatedAt = MaintenanceSeed.At });
    }
}

public class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> builder)
    {
        builder.ToTable("Suppliers");
        builder.Property(s => s.Name).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SupplierKind.External);
        builder.Property(s => s.Phone).HasMaxLength(30);
        builder.Property(s => s.Notes).HasMaxLength(1000);

        builder.HasData(new Supplier
        {
            Id = 1,
            Name = "الفني الداخلي",
            Kind = SupplierKind.Internal,
            IsVatRegistered = false,
            IsActive = true,
            CreatedAt = MaintenanceSeed.At
        });
    }
}

public class AssetConfiguration : IEntityTypeConfiguration<Asset>
{
    public void Configure(EntityTypeBuilder<Asset> builder)
    {
        builder.ToTable("Assets");
        builder.Property(a => a.Code).IsRequired().HasMaxLength(40);
        builder.Property(a => a.Name).IsRequired().HasMaxLength(200);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(AssetStatus.Good);
        builder.Property(a => a.ReplacementCost).HasColumnType("decimal(18,2)");
        builder.Property(a => a.Notes).HasMaxLength(1000);
        builder.HasIndex(a => a.Code).IsUnique();
        builder.HasIndex(a => a.BranchId);

        builder.HasOne(a => a.Branch).WithMany().HasForeignKey(a => a.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.Category).WithMany().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class MaintenanceSettingsConfiguration : IEntityTypeConfiguration<MaintenanceSettings>
{
    public void Configure(EntityTypeBuilder<MaintenanceSettings> builder)
    {
        builder.ToTable("MaintenanceSettings");
        builder.Property(s => s.VatRatePercent).HasColumnType("decimal(5,2)");
        builder.Property(s => s.CurrencySymbolAr).IsRequired().HasMaxLength(10);
        builder.Property(s => s.CurrencyCodeEn).IsRequired().HasMaxLength(10);

        // The single settings row (decided 2026-10-06): SLA Urgent 24 / High 48 / Normal 72 / Low 168
        // calendar hours, VAT 15%, Saudi Riyal.
        builder.HasData(new MaintenanceSettings
        {
            Id = 1,
            SlaHoursUrgent = 24,
            SlaHoursHigh = 48,
            SlaHoursNormal = 72,
            SlaHoursLow = 168,
            VatRatePercent = 15m,
            CurrencySymbolAr = "ر.س",
            CurrencyCodeEn = "SAR",
            CreatedAt = MaintenanceSeed.At
        });
    }
}

public class WorkOrderConfiguration : IEntityTypeConfiguration<WorkOrder>
{
    public void Configure(EntityTypeBuilder<WorkOrder> builder)
    {
        builder.ToTable("WorkOrders");
        builder.Property(w => w.Title).IsRequired().HasMaxLength(200);
        builder.Property(w => w.Priority).HasConversion<string>().HasMaxLength(20).HasDefaultValue(WorkOrderPriority.Normal);
        builder.Property(w => w.Stage).HasConversion<string>().HasMaxLength(30).HasDefaultValue(WorkOrderStage.TicketReceived);
        builder.Property(w => w.IsBackfilled).HasDefaultValue(false); // 2026-10-07
        builder.Property(w => w.AssessmentNotes).HasMaxLength(2000);
        builder.Property(w => w.AssessedById).HasMaxLength(450);
        builder.Property(w => w.NoCostReason).HasMaxLength(1000);
        builder.Property(w => w.CreatedBy).HasMaxLength(450);
        builder.Property(w => w.UpdatedBy).HasMaxLength(450);

        // 1:1 with Ticket — a ticket has at most one work order.
        builder.HasOne(w => w.Ticket).WithMany().HasForeignKey(w => w.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(w => w.TicketId).IsUnique();

        builder.HasOne(w => w.Category).WithMany().HasForeignKey(w => w.CategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(w => w.Asset).WithMany().HasForeignKey(w => w.AssetId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(w => w.ExecutorSupplier).WithMany().HasForeignKey(w => w.ExecutorSupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(w => w.AssessedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(w => new { w.Stage, w.SlaDueAt });

        // 2026-10-06 (phase 2): stages 6–8.
        builder.Property(w => w.BranchConfirmedById).HasMaxLength(450);
        builder.Property(w => w.BranchRejectedById).HasMaxLength(450);
        builder.Property(w => w.BranchRejectionReason).HasMaxLength(1000);
        builder.Property(w => w.ClosedById).HasMaxLength(450);
        builder.Property(w => w.ClosedByRole).HasMaxLength(30);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(w => w.BranchConfirmedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(w => w.BranchRejectedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(w => w.ClosedById).OnDelete(DeleteBehavior.Restrict);
    }
}

public class WorkOrderStageLogConfiguration : IEntityTypeConfiguration<WorkOrderStageLog>
{
    public void Configure(EntityTypeBuilder<WorkOrderStageLog> builder)
    {
        builder.ToTable("WorkOrderStageLogs");
        builder.Property(l => l.FromStage).HasConversion<string>().HasMaxLength(30);
        builder.Property(l => l.ToStage).HasConversion<string>().HasMaxLength(30).HasDefaultValue(WorkOrderStage.TicketReceived);
        builder.Property(l => l.ActorUserId).IsRequired().HasMaxLength(450);
        builder.Property(l => l.ActorRole).IsRequired().HasMaxLength(30);
        builder.Property(l => l.Notes).HasMaxLength(2000);

        builder.HasOne(l => l.WorkOrder).WithMany(w => w.StageLogs).HasForeignKey(l => l.WorkOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.WorkOrderId, l.At });
    }
}

public class QuotationConfiguration : IEntityTypeConfiguration<Quotation>
{
    public void Configure(EntityTypeBuilder<Quotation> builder)
    {
        builder.ToTable("Quotations");
        builder.Property(q => q.Description).IsRequired().HasMaxLength(1000);
        builder.Property(q => q.PreTaxAmount).HasColumnType("decimal(18,2)");
        builder.Property(q => q.VatAmount).HasColumnType("decimal(18,2)");
        builder.Property(q => q.Total).HasColumnType("decimal(18,2)");
        builder.Property(q => q.WarrantyText).HasMaxLength(200);
        builder.Property(q => q.FileUrl).HasMaxLength(1000);
        builder.Property(q => q.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(QuotationStatus.Collected);
        builder.Property(q => q.DecisionReason).HasMaxLength(1000);
        builder.Property(q => q.DecidedById).HasMaxLength(450);
        builder.Property(q => q.CreatedBy).HasMaxLength(450);
        builder.Property(q => q.UpdatedBy).HasMaxLength(450);

        builder.HasOne(q => q.WorkOrder).WithMany(w => w.Quotations).HasForeignKey(q => q.WorkOrderId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(q => q.Supplier).WithMany().HasForeignKey(q => q.SupplierId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(q => q.DecidedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(q => q.WorkOrderId);
        // At most one live (Nominated/Approved) quotation per work order — backs up the server check.
        // Named index: a second unnamed HasIndex on the same column would just reconfigure the first one.
        builder.HasIndex(q => q.WorkOrderId, "IX_Quotations_WorkOrderId_Live")
            .IsUnique()
            .HasFilter("[Status] IN (N'Nominated', N'Approved')");
        builder.HasIndex(q => q.Status);
    }
}

public class MaintenanceApprovalLogConfiguration : IEntityTypeConfiguration<MaintenanceApprovalLog>
{
    public void Configure(EntityTypeBuilder<MaintenanceApprovalLog> builder)
    {
        builder.ToTable("MaintenanceApprovalLogs");
        builder.Property(l => l.EntityType).HasConversion<string>().HasMaxLength(20).HasDefaultValue(MaintenanceApprovalEntity.Quotation);
        builder.Property(l => l.Action).HasConversion<string>().HasMaxLength(20).HasDefaultValue(MaintenanceApprovalAction.Nominated);
        builder.Property(l => l.Amount).HasColumnType("decimal(18,2)");
        builder.Property(l => l.Reason).HasMaxLength(1000);
        builder.Property(l => l.ActorUserId).IsRequired().HasMaxLength(450);
        builder.Property(l => l.ActorRole).IsRequired().HasMaxLength(30);

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        // Polymorphic EntityId (Quotation / Invoice) — not a FK. WorkOrderId is informational, no FK
        // either, so the log stays append-only even if a work order is ever removed.
        builder.HasIndex(l => new { l.EntityType, l.EntityId });
        builder.HasIndex(l => l.At);
    }
}

// 2026-10-06 (maintenance phase 4): monthly budget + settings change log. MaintenanceSettings.RepairTimeTargetHours
// is a plain nullable int (no configuration needed).
public class MaintenanceBudgetConfiguration : IEntityTypeConfiguration<MaintenanceBudget>
{
    public void Configure(EntityTypeBuilder<MaintenanceBudget> builder)
    {
        builder.ToTable("MaintenanceBudgets");
        builder.Property(b => b.Amount).HasColumnType("decimal(18,2)");
        builder.Property(b => b.CreatedBy).HasMaxLength(450);
        builder.Property(b => b.UpdatedBy).HasMaxLength(450);
        builder.HasIndex(b => new { b.Year, b.Month }).IsUnique();
    }
}

public class MaintenanceSettingsChangeLogConfiguration : IEntityTypeConfiguration<MaintenanceSettingsChangeLog>
{
    public void Configure(EntityTypeBuilder<MaintenanceSettingsChangeLog> builder)
    {
        builder.ToTable("MaintenanceSettingsChangeLogs");
        builder.Property(l => l.Field).IsRequired().HasMaxLength(50);
        builder.Property(l => l.OldValue).HasMaxLength(100);
        builder.Property(l => l.NewValue).HasMaxLength(100);
        builder.Property(l => l.ChangedById).IsRequired().HasMaxLength(450);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.ChangedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => l.ChangedAt);
    }
}
