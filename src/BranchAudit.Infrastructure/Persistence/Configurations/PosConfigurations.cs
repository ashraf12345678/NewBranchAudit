using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-12-01: POS («نقطة البيع», inventory phase 4) — migration AddPos. Tables prefixed «Pos». NO foreign key into the
// rest of the system (BranchId, ProductId, ProductSizeId, SalesShiftEntryId, SalesAppId, CashierUserId, RecipeVersionId,
// ConsumedInDayId are plain columns + indexes) so the module can be extracted; only Pos → Pos FKs. Enums as strings with
// the zero value as default (rule 5). Money decimal(18,2); VAT rate decimal(5,2); size factor decimal(6,3).

public class PosOrderConfiguration : IEntityTypeConfiguration<PosOrder>
{
    public void Configure(EntityTypeBuilder<PosOrder> builder)
    {
        builder.ToTable("PosOrders");
        builder.Property(o => o.Channel).HasConversion<string>().HasMaxLength(30).HasDefaultValue(SalesChannel.DineIn);
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(PosOrderStatus.Open);
        builder.Property(o => o.SalesAppName).HasMaxLength(100);
        builder.Property(o => o.Subtotal).HasColumnType("decimal(18,2)");
        builder.Property(o => o.Vat).HasColumnType("decimal(18,2)");
        builder.Property(o => o.Total).HasColumnType("decimal(18,2)");
        builder.Property(o => o.VatRatePercent).HasColumnType("decimal(5,2)");
        builder.Property(o => o.CashierUserId).IsRequired().HasMaxLength(450);
        builder.Property(o => o.CreatedBy).IsRequired().HasMaxLength(450);
        builder.Property(o => o.VoidedBy).HasMaxLength(450);
        builder.Property(o => o.CancelledBy).HasMaxLength(450);
        builder.Property(o => o.Note).HasMaxLength(200);
        builder.Property(o => o.Reason).HasMaxLength(300);
        builder.Property(o => o.VoidReason).HasMaxLength(300);
        builder.Property(o => o.RowVersion).IsRowVersion();
        builder.HasOne(o => o.RefundOf).WithMany().HasForeignKey(o => o.RefundOfOrderId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(o => new { o.BranchId, o.Number }).IsUnique();
        builder.HasIndex(o => new { o.BranchId, o.BusinessDate, o.Status });
        builder.HasIndex(o => new { o.SalesShiftEntryId, o.Status });
        builder.HasIndex(o => o.ConsumedInDayId);
        builder.HasIndex(o => o.RefundOfOrderId);
    }
}

public class PosOrderLineConfiguration : IEntityTypeConfiguration<PosOrderLine>
{
    public void Configure(EntityTypeBuilder<PosOrderLine> builder)
    {
        builder.ToTable("PosOrderLines", t => t.HasCheckConstraint("CK_PosOrderLines_Quantity", "[Quantity] <> 0"));
        builder.Property(l => l.ProductName).IsRequired().HasMaxLength(150);
        builder.Property(l => l.ProductNameEn).HasMaxLength(150);
        builder.Property(l => l.SizeName).IsRequired().HasMaxLength(100);
        builder.Property(l => l.SizeNameEn).HasMaxLength(100);
        builder.Property(l => l.SizeFactor).HasColumnType("decimal(6,3)");
        builder.Property(l => l.UnitPrice).HasColumnType("decimal(18,2)");
        builder.Property(l => l.LineNet).HasColumnType("decimal(18,2)");
        builder.Property(l => l.LineVat).HasColumnType("decimal(18,2)");
        builder.Property(l => l.LineTotal).HasColumnType("decimal(18,2)");
        builder.Property(l => l.Note).HasMaxLength(200);
        builder.HasOne(l => l.Order).WithMany(o => o.Lines).HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => l.ProductSizeId);
        builder.HasIndex(l => l.RefundOfLineId);
    }
}

public class PosPaymentConfiguration : IEntityTypeConfiguration<PosPayment>
{
    public void Configure(EntityTypeBuilder<PosPayment> builder)
    {
        builder.ToTable("PosPayments");
        builder.Property(p => p.Method).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesPaymentMethod.Cash);
        builder.Property(p => p.Amount).HasColumnType("decimal(18,2)");
        builder.Property(p => p.Tendered).HasColumnType("decimal(18,2)");
        builder.Property(p => p.Change).HasColumnType("decimal(18,2)");
        builder.HasOne(p => p.Order).WithMany(o => o.Payments).HasForeignKey(p => p.OrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class PosSequenceConfiguration : IEntityTypeConfiguration<PosSequence>
{
    public void Configure(EntityTypeBuilder<PosSequence> builder)
    {
        builder.ToTable("PosSequences");
        builder.HasKey(s => s.BranchId);
        builder.Property(s => s.BranchId).ValueGeneratedNever();
    }
}

public class PosSettingsConfiguration : IEntityTypeConfiguration<PosSettings>
{
    public void Configure(EntityTypeBuilder<PosSettings> builder)
    {
        builder.ToTable("PosSettings");
        builder.Property(s => s.ReceiptHeader).HasMaxLength(300);
        builder.Property(s => s.ReceiptFooter).HasMaxLength(300);
        builder.Property(s => s.TaxNumber).HasMaxLength(30);
        builder.Property(s => s.UpdatedBy).HasMaxLength(450);
    }
}

public class PosBranchSettingConfiguration : IEntityTypeConfiguration<PosBranchSetting>
{
    public void Configure(EntityTypeBuilder<PosBranchSetting> builder)
    {
        builder.ToTable("PosBranchSettings");
        builder.Property(s => s.UpdatedBy).HasMaxLength(450);
        builder.HasIndex(s => s.BranchId).IsUnique();
    }
}

public class PosShiftCloseConfiguration : IEntityTypeConfiguration<PosShiftClose>
{
    public void Configure(EntityTypeBuilder<PosShiftClose> builder)
    {
        builder.ToTable("PosShiftCloses");
        builder.Property(c => c.CashierUserId).IsRequired().HasMaxLength(450);
        builder.Property(c => c.ClosedBy).IsRequired().HasMaxLength(450);
        builder.Property(c => c.Gross).HasColumnType("decimal(18,2)");
        builder.Property(c => c.ExpectedCash).HasColumnType("decimal(18,2)");
        builder.Property(c => c.CountedCash).HasColumnType("decimal(18,2)");
        builder.Property(c => c.Difference).HasColumnType("decimal(18,2)");
        builder.Property(c => c.Note).HasMaxLength(500);
        builder.HasIndex(c => c.SalesShiftEntryId);
    }
}
