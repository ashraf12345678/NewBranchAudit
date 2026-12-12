using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-11-22: Inventory («المخزن»), phase 1 — migration AddInventoryWarehouse.
// Conventions: enums as strings with the zero value as an explicit default (rule 5); quantities decimal(18,3) in the
// item's UOM unit; bool IsActive with HasDefaultValue(true).HasSentinel(true); items / sections / locations / branches are
// Restrict (soft delete only — old orders and movements must still resolve them). Seed: the main warehouse (Id 1).

internal static class InventorySeed
{
    public static readonly DateTime At = new(2026, 11, 22, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>«المخزن الرئيسي» — the only warehouse in phase 1.</summary>
    public const int MainWarehouseId = 1;
}

public class ItemSectionConfiguration : IEntityTypeConfiguration<ItemSection>
{
    public void Configure(EntityTypeBuilder<ItemSection> builder)
    {
        builder.ToTable("ItemSections");
        builder.Property(s => s.Name).IsRequired().HasMaxLength(100);
        builder.Property(s => s.NameEn).HasMaxLength(100);
        builder.Property(s => s.SourceKey).HasMaxLength(100);
        builder.Property(s => s.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(s => s.CreatedBy).HasMaxLength(450);
        builder.Property(s => s.UpdatedBy).HasMaxLength(450);
        builder.HasIndex(s => s.SourceKey).IsUnique().HasFilter("[SourceKey] IS NOT NULL");
    }
}

public class InventoryItemConfiguration : IEntityTypeConfiguration<InventoryItem>
{
    public void Configure(EntityTypeBuilder<InventoryItem> builder)
    {
        builder.ToTable("InventoryItems");
        builder.Property(i => i.ErpCode).HasMaxLength(50);
        builder.Property(i => i.Name).IsRequired().HasMaxLength(200);
        builder.Property(i => i.NameEn).HasMaxLength(200);
        builder.Property(i => i.ImportedName).HasMaxLength(200);
        builder.Property(i => i.Category).HasConversion<string>().HasMaxLength(30).HasDefaultValue(ItemCategory.Food);
        builder.Property(i => i.UomText).IsRequired().HasMaxLength(50);
        builder.Property(i => i.PackLabel).HasMaxLength(30);
        builder.Property(i => i.PackSize).HasColumnType("decimal(18,3)");
        builder.Property(i => i.BaseUnit).HasMaxLength(20);
        builder.Property(i => i.MinWarehouseQty).HasColumnType("decimal(18,3)");
        builder.Property(i => i.DefaultBranchMinQty).HasColumnType("decimal(18,3)"); // 2026-11-28
        // 2026-11-28 (menu & recipes): the unit bridge + hand-entered cost.
        builder.Property(i => i.RecipeUnit).HasMaxLength(20);
        builder.Property(i => i.RecipeUnitsPerStockUnit).HasColumnType("decimal(18,4)");
        builder.Property(i => i.CostPerStockUnit).HasColumnType("decimal(18,4)");
        builder.Property(i => i.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(i => i.CreatedBy).HasMaxLength(450);
        builder.Property(i => i.UpdatedBy).HasMaxLength(450);

        builder.HasOne(i => i.Section).WithMany(s => s.Items).HasForeignKey(i => i.SectionId).OnDelete(DeleteBehavior.Restrict);
        // كود ERP فريد لما يكون موجود (31 صنف في الشيت من غير كود)
        builder.HasIndex(i => i.ErpCode).IsUnique().HasFilter("[ErpCode] IS NOT NULL");
        builder.HasIndex(i => new { i.SectionId, i.SortOrder });
    }
}

public class StockLocationConfiguration : IEntityTypeConfiguration<StockLocation>
{
    public void Configure(EntityTypeBuilder<StockLocation> builder)
    {
        builder.ToTable("StockLocations");
        builder.Property(l => l.Name).IsRequired().HasMaxLength(200);
        builder.Property(l => l.NameEn).HasMaxLength(200);
        builder.Property(l => l.Kind).HasConversion<string>().HasMaxLength(20).HasDefaultValue(StockLocationKind.Warehouse);
        builder.Property(l => l.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(l => l.CreatedBy).HasMaxLength(450);
        builder.Property(l => l.UpdatedBy).HasMaxLength(450);
        builder.HasOne(l => l.Branch).WithMany().HasForeignKey(l => l.BranchId).OnDelete(DeleteBehavior.Restrict);
        // موقع واحد بس لكل فرع (بيتعمل أول مرة الفرع يأكد استلام)
        builder.HasIndex(l => l.BranchId).IsUnique().HasFilter("[BranchId] IS NOT NULL");

        builder.HasData(new StockLocation
        {
            Id = InventorySeed.MainWarehouseId, Name = "المخزن الرئيسي", NameEn = "Main warehouse",
            Kind = StockLocationKind.Warehouse, IsActive = true, CreatedAt = InventorySeed.At
        });
    }
}

public class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> builder)
    {
        builder.ToTable("StockBalances", t => t.HasCheckConstraint("CK_StockBalances_NotNegative", "[Quantity] >= 0"));
        builder.Property(b => b.Quantity).HasColumnType("decimal(18,3)");
        builder.HasOne(b => b.Location).WithMany().HasForeignKey(b => b.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(b => b.Item).WithMany().HasForeignKey(b => b.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => new { b.LocationId, b.ItemId }).IsUnique();
    }
}

public class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> builder)
    {
        builder.ToTable("StockMovements");
        builder.Property(m => m.Quantity).HasColumnType("decimal(18,3)");
        builder.Property(m => m.BalanceAfter).HasColumnType("decimal(18,3)");
        builder.Property(m => m.Type).HasConversion<string>().HasMaxLength(30).HasDefaultValue(StockMovementType.SupplierReceipt);
        builder.Property(m => m.Reference).HasMaxLength(100);
        builder.Property(m => m.UserId).IsRequired().HasMaxLength(450);
        builder.Property(m => m.Note).HasMaxLength(500);
        builder.HasOne(m => m.Item).WithMany().HasForeignKey(m => m.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Location).WithMany().HasForeignKey(m => m.LocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.StockRequest).WithMany().HasForeignKey(m => m.StockRequestId).OnDelete(DeleteBehavior.Restrict);
        // 2026-11-28: phase 2 links (day close, transfer, reversal of a reopened day).
        builder.HasOne<BranchInventoryDay>().WithMany().HasForeignKey(m => m.BranchInventoryDayId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StockTransfer>().WithMany().HasForeignKey(m => m.StockTransferId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.ReversalOf).WithMany().HasForeignKey(m => m.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => m.BranchInventoryDayId);
        builder.HasIndex(m => m.StockTransferId);
        builder.HasIndex(m => m.ReversalOfId);
        builder.HasIndex(m => new { m.LocationId, m.BusinessDate });
        builder.HasIndex(m => new { m.LocationId, m.ItemId, m.Id });
        builder.HasIndex(m => m.StockRequestId);
        builder.HasIndex(m => m.BusinessDate);
    }
}

public class StockRequestConfiguration : IEntityTypeConfiguration<StockRequest>
{
    public void Configure(EntityTypeBuilder<StockRequest> builder)
    {
        builder.ToTable("StockRequests");
        builder.Property(r => r.Number).IsRequired().HasMaxLength(20);
        builder.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20).HasDefaultValue(StockRequestKind.Regular);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(30).HasDefaultValue(StockRequestStatus.Draft);
        builder.Property(r => r.Priority).HasConversion<string>().HasMaxLength(20).HasDefaultValue(StockRequestPriority.Normal);
        builder.Property(r => r.Notes).HasMaxLength(1000);
        builder.Property(r => r.ReceiptNote).HasMaxLength(1000);
        builder.Property(r => r.RejectReason).HasMaxLength(500);
        builder.Property(r => r.RowVersion).IsRowVersion();
        foreach (var p in new[] { nameof(StockRequest.CreatedBy), nameof(StockRequest.UpdatedBy), nameof(StockRequest.SubmittedBy),
                     nameof(StockRequest.ApprovedBy), nameof(StockRequest.ShippedBy), nameof(StockRequest.ReceivedBy),
                     nameof(StockRequest.RejectedBy), nameof(StockRequest.CancelledBy) })
            builder.Property<string?>(p).HasMaxLength(450);

        builder.HasOne(r => r.Branch).WithMany().HasForeignKey(r => r.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.FromLocation).WithMany().HasForeignKey(r => r.FromLocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.Number).IsUnique();
        builder.HasIndex(r => new { r.Status, r.BranchId });
        builder.HasIndex(r => r.BranchId);
    }
}

public class StockRequestLineConfiguration : IEntityTypeConfiguration<StockRequestLine>
{
    public void Configure(EntityTypeBuilder<StockRequestLine> builder)
    {
        builder.ToTable("StockRequestLines");
        builder.Property(l => l.Requested).HasColumnType("decimal(18,3)");
        builder.Property(l => l.Approved).HasColumnType("decimal(18,3)");
        builder.Property(l => l.Sent).HasColumnType("decimal(18,3)");
        builder.Property(l => l.Received).HasColumnType("decimal(18,3)");
        builder.Property(l => l.Note).HasMaxLength(500);
        builder.HasOne(l => l.StockRequest).WithMany(r => r.Lines).HasForeignKey(l => l.StockRequestId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(l => l.Item).WithMany().HasForeignKey(l => l.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.StockRequestId, l.ItemId }).IsUnique();
    }
}

public class StockRequestAttachmentConfiguration : IEntityTypeConfiguration<StockRequestAttachment>
{
    public void Configure(EntityTypeBuilder<StockRequestAttachment> builder)
    {
        builder.ToTable("StockRequestAttachments");
        builder.Property(a => a.Purpose).HasConversion<string>().HasMaxLength(20).HasDefaultValue(StockAttachmentPurpose.Request);
        builder.Property(a => a.FilePath).IsRequired().HasMaxLength(500);
        builder.Property(a => a.FileName).IsRequired().HasMaxLength(255);
        builder.Property(a => a.ContentType).IsRequired().HasMaxLength(100);
        builder.Property(a => a.UploadedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(a => a.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.CreatedBy).HasMaxLength(450);
        builder.Property(a => a.UpdatedBy).HasMaxLength(450);
        builder.HasOne(a => a.StockRequest).WithMany(r => r.Attachments).HasForeignKey(a => a.StockRequestId).OnDelete(DeleteBehavior.Cascade);
    }
}
