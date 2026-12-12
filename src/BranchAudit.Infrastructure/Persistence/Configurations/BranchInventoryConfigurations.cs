using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-11-28: Inventory phase 2 — migration AddBranchInventory: the branch daily inventory sheet («جرد اليوم»), branch
// minimums, transfers between branches. Same conventions as InventoryConfigurations (enums as strings with the zero
// value as an explicit default; quantities decimal(18,3); items / branches Restrict). Days / transfers carry a
// rowversion (a second close / reopen / receipt at the same time → 409).

public class BranchInventoryDayConfiguration : IEntityTypeConfiguration<BranchInventoryDay>
{
    public void Configure(EntityTypeBuilder<BranchInventoryDay> builder)
    {
        builder.ToTable("BranchInventoryDays");
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(BranchInventoryDayStatus.Open);
        builder.Property(d => d.ClosedBy).HasMaxLength(450);
        builder.Property(d => d.CreatedBy).HasMaxLength(450);
        builder.Property(d => d.UpdatedBy).HasMaxLength(450);
        builder.Property(d => d.RowVersion).IsRowVersion();
        builder.HasOne(d => d.Branch).WithMany().HasForeignKey(d => d.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => new { d.BranchId, d.BusinessDate }).IsUnique();
        builder.HasIndex(d => new { d.Status, d.BranchId });
    }
}

public class BranchInventoryDayReopenConfiguration : IEntityTypeConfiguration<BranchInventoryDayReopen>
{
    public void Configure(EntityTypeBuilder<BranchInventoryDayReopen> builder)
    {
        builder.ToTable("BranchInventoryDayReopens");
        builder.Property(r => r.ReopenedBy).IsRequired().HasMaxLength(450);
        builder.Property(r => r.Reason).IsRequired().HasMaxLength(300);
        builder.HasOne(r => r.Day).WithMany(d => d.Reopens).HasForeignKey(r => r.DayId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class BranchInventoryEntryConfiguration : IEntityTypeConfiguration<BranchInventoryEntry>
{
    public void Configure(EntityTypeBuilder<BranchInventoryEntry> builder)
    {
        builder.ToTable("BranchInventoryEntries");
        builder.Property(e => e.Sales).HasColumnType("decimal(18,3)");
        builder.Property(e => e.WastageOverStock).HasColumnType("decimal(18,3)");
        builder.Property(e => e.WastageOverProduction).HasColumnType("decimal(18,3)");
        builder.Property(e => e.ExternalDamage).HasColumnType("decimal(18,3)");
        builder.Property(e => e.InternalDamage).HasColumnType("decimal(18,3)");
        builder.Property(e => e.TransferQty).HasColumnType("decimal(18,3)");
        builder.Property(e => e.CountedQty).HasColumnType("decimal(18,3)");
        builder.Property(e => e.SnapOpening).HasColumnType("decimal(18,3)");
        builder.Property(e => e.SnapOrdered).HasColumnType("decimal(18,3)");
        builder.Property(e => e.SnapReceived).HasColumnType("decimal(18,3)");
        builder.Property(e => e.SnapTransferIn).HasColumnType("decimal(18,3)");
        builder.Property(e => e.SnapClosing).HasColumnType("decimal(18,3)");
        builder.Property(e => e.SnapVariance).HasColumnType("decimal(18,3)");
        builder.Property(e => e.SalesFromRecipes).HasColumnType("decimal(18,3)"); // 2026-12-01 (phase 4)
        builder.Property(e => e.SalesSource).HasConversion<string>().HasMaxLength(20).HasDefaultValue(BranchSalesSource.Manual);
        builder.Property(e => e.WastageReason).HasMaxLength(300);
        builder.Property(e => e.Note).HasMaxLength(500);
        builder.Property(e => e.UpdatedBy).HasMaxLength(450);
        builder.HasOne(e => e.Day).WithMany(d => d.Entries).HasForeignKey(e => e.DayId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.Item).WithMany().HasForeignKey(e => e.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.TransferToBranch).WithMany().HasForeignKey(e => e.TransferToBranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.DayId, e.ItemId }).IsUnique();
    }
}

public class BranchItemMinimumConfiguration : IEntityTypeConfiguration<BranchItemMinimum>
{
    public void Configure(EntityTypeBuilder<BranchItemMinimum> builder)
    {
        builder.ToTable("BranchItemMinimums");
        builder.Property(m => m.MinQty).HasColumnType("decimal(18,3)");
        builder.Property(m => m.UpdatedBy).HasMaxLength(450);
        builder.HasOne(m => m.Branch).WithMany().HasForeignKey(m => m.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Item).WithMany().HasForeignKey(m => m.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(m => new { m.BranchId, m.ItemId }).IsUnique();
    }
}

public class StockTransferConfiguration : IEntityTypeConfiguration<StockTransfer>
{
    public void Configure(EntityTypeBuilder<StockTransfer> builder)
    {
        builder.ToTable("StockTransfers");
        builder.Property(t => t.Number).IsRequired().HasMaxLength(20);
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(30).HasDefaultValue(StockTransferStatus.Sent);
        builder.Property(t => t.ReceiptNote).HasMaxLength(1000);
        builder.Property(t => t.RowVersion).IsRowVersion();
        builder.Property(t => t.CreatedBy).HasMaxLength(450);
        builder.Property(t => t.UpdatedBy).HasMaxLength(450);
        builder.Property(t => t.SentBy).HasMaxLength(450);
        builder.Property(t => t.ReceivedBy).HasMaxLength(450);
        builder.Property(t => t.CancelledBy).HasMaxLength(450);
        builder.HasOne(t => t.FromBranch).WithMany().HasForeignKey(t => t.FromBranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(t => t.ToBranch).WithMany().HasForeignKey(t => t.ToBranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(t => t.SourceDay).WithMany().HasForeignKey(t => t.SourceDayId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(t => t.Number).IsUnique();
        // ONE transfer per (sender day, target branch) — the day close creates or updates it
        builder.HasIndex(t => new { t.SourceDayId, t.ToBranchId }).IsUnique();
        builder.HasIndex(t => new { t.ToBranchId, t.Status });
    }
}

public class StockTransferLineConfiguration : IEntityTypeConfiguration<StockTransferLine>
{
    public void Configure(EntityTypeBuilder<StockTransferLine> builder)
    {
        builder.ToTable("StockTransferLines");
        builder.Property(l => l.Sent).HasColumnType("decimal(18,3)");
        builder.Property(l => l.Received).HasColumnType("decimal(18,3)");
        builder.Property(l => l.Note).HasMaxLength(500);
        builder.HasOne(l => l.Transfer).WithMany(t => t.Lines).HasForeignKey(l => l.TransferId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(l => l.Item).WithMany().HasForeignKey(l => l.ItemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.TransferId, l.ItemId }).IsUnique();
    }
}

public class StockTransferAttachmentConfiguration : IEntityTypeConfiguration<StockTransferAttachment>
{
    public void Configure(EntityTypeBuilder<StockTransferAttachment> builder)
    {
        builder.ToTable("StockTransferAttachments");
        builder.Property(a => a.FilePath).IsRequired().HasMaxLength(500);
        builder.Property(a => a.FileName).IsRequired().HasMaxLength(255);
        builder.Property(a => a.ContentType).IsRequired().HasMaxLength(100);
        builder.Property(a => a.UploadedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(a => a.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.CreatedBy).HasMaxLength(450);
        builder.Property(a => a.UpdatedBy).HasMaxLength(450);
        builder.HasOne(a => a.Transfer).WithMany(t => t.Attachments).HasForeignKey(a => a.TransferId).OnDelete(DeleteBehavior.Cascade);
    }
}
