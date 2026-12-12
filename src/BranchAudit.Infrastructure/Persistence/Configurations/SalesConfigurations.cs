using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BranchAudit.Infrastructure.Persistence.Configurations;

// 2026-10-21: Sales («المبيعات»), phase 1 — migration AddSales (2026-10-24: regenerated for the shift grain — day → shifts → lines).
// Conventions: enums as strings with the zero value as an explicit default (rule 5), money decimal(18,2),
// commission rate (percent) decimal(5,2). Shifts cascade with their day, lines with their shift; apps / branches are Restrict
// (never hard-deleted while used). Seeds: the three delivery apps of the brief + one row per payment method.

internal static class SalesSeed
{
    /// <summary>Fixed timestamp for HasData rows (seed data must be constant).</summary>
    public static readonly DateTime At = new(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Seeded rates apply to every past day (so a day logged before any edit always has a rate).</summary>
    public static readonly DateOnly RatesFrom = new(2020, 1, 1);
}

public class DailySalesEntryConfiguration : IEntityTypeConfiguration<DailySalesEntry>
{
    public void Configure(EntityTypeBuilder<DailySalesEntry> builder)
    {
        builder.ToTable("DailySalesEntries");
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesEntryStatus.Draft);
        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.Property(e => e.CreatedBy).HasMaxLength(450);
        builder.Property(e => e.UpdatedBy).HasMaxLength(450);
        builder.Property(e => e.ApprovedBy).HasMaxLength(450);
        builder.Property(e => e.UnlockedBy).HasMaxLength(450);

        builder.HasOne(e => e.Branch).WithMany().HasForeignKey(e => e.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => new { e.BranchId, e.BusinessDate }).IsUnique();
        builder.HasIndex(e => e.BusinessDate);
    }
}

public class SalesShiftEntryConfiguration : IEntityTypeConfiguration<SalesShiftEntry>
{
    public void Configure(EntityTypeBuilder<SalesShiftEntry> builder)
    {
        builder.ToTable("SalesShiftEntries");
        builder.Property(e => e.Shift).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesShift.Morning);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesShiftStatus.Open);
        builder.Property(e => e.Source).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesEntrySource.Manual);
        builder.Property(e => e.CashierUserId).IsRequired().HasMaxLength(450);
        builder.Property(e => e.Gross).HasColumnType("decimal(18,2)");
        builder.Property(e => e.Tax).HasColumnType("decimal(18,2)");
        builder.Property(e => e.Discounts).HasColumnType("decimal(18,2)");
        builder.Property(e => e.VoidAmount).HasColumnType("decimal(18,2)");
        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.Property(e => e.ReturnNote).HasMaxLength(500);
        builder.Property(e => e.ReturnedBy).HasMaxLength(450);
        builder.Property(e => e.CreatedBy).HasMaxLength(450);
        builder.Property(e => e.UpdatedBy).HasMaxLength(450);

        builder.HasOne(e => e.Day).WithMany(d => d.Shifts).HasForeignKey(e => e.DailySalesEntryId).OnDelete(DeleteBehavior.Cascade);
        // كاشير واحد بس لكل شيفت في اليوم
        builder.HasIndex(e => new { e.DailySalesEntryId, e.Shift }).IsUnique();
        builder.HasIndex(e => e.CashierUserId);
    }
}

public class DailySalesChannelLineConfiguration : IEntityTypeConfiguration<DailySalesChannelLine>
{
    public void Configure(EntityTypeBuilder<DailySalesChannelLine> builder)
    {
        builder.ToTable("DailySalesChannelLines");
        builder.Property(l => l.Channel).HasConversion<string>().HasMaxLength(30).HasDefaultValue(SalesChannel.DineIn);
        builder.Property(l => l.Amount).HasColumnType("decimal(18,2)");
        builder.HasOne(l => l.ShiftEntry).WithMany(e => e.ChannelLines).HasForeignKey(l => l.SalesShiftEntryId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => new { l.SalesShiftEntryId, l.Channel }).IsUnique();
    }
}

public class DailySalesAppLineConfiguration : IEntityTypeConfiguration<DailySalesAppLine>
{
    public void Configure(EntityTypeBuilder<DailySalesAppLine> builder)
    {
        builder.ToTable("DailySalesAppLines");
        builder.Property(l => l.Amount).HasColumnType("decimal(18,2)");
        builder.Property(l => l.CommissionRate).HasColumnType("decimal(5,2)");
        builder.Property(l => l.CommissionAmount).HasColumnType("decimal(18,2)");
        builder.HasOne(l => l.ShiftEntry).WithMany(e => e.AppLines).HasForeignKey(l => l.SalesShiftEntryId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(l => l.App).WithMany().HasForeignKey(l => l.SalesAppId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(l => new { l.SalesShiftEntryId, l.SalesAppId }).IsUnique();
    }
}

public class DailySalesPaymentLineConfiguration : IEntityTypeConfiguration<DailySalesPaymentLine>
{
    public void Configure(EntityTypeBuilder<DailySalesPaymentLine> builder)
    {
        builder.ToTable("DailySalesPaymentLines");
        builder.Property(l => l.Method).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesPaymentMethod.Cash);
        builder.Property(l => l.Amount).HasColumnType("decimal(18,2)");
        builder.HasOne(l => l.ShiftEntry).WithMany(e => e.PaymentLines).HasForeignKey(l => l.SalesShiftEntryId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(l => new { l.SalesShiftEntryId, l.Method }).IsUnique();
    }
}

public class SalesAttachmentConfiguration : IEntityTypeConfiguration<SalesAttachment>
{
    public void Configure(EntityTypeBuilder<SalesAttachment> builder)
    {
        builder.ToTable("SalesAttachments");
        builder.Property(a => a.FilePath).IsRequired().HasMaxLength(500);
        builder.Property(a => a.FileName).IsRequired().HasMaxLength(255);
        builder.Property(a => a.ContentType).IsRequired().HasMaxLength(100);
        builder.Property(a => a.UploadedByUserId).IsRequired().HasMaxLength(450);
        builder.Property(a => a.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.CreatedBy).HasMaxLength(450);
        builder.Property(a => a.UpdatedBy).HasMaxLength(450);
        builder.HasOne(a => a.ShiftEntry).WithMany(e => e.Attachments).HasForeignKey(a => a.SalesShiftEntryId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class SalesAppConfiguration : IEntityTypeConfiguration<SalesApp>
{
    public void Configure(EntityTypeBuilder<SalesApp> builder)
    {
        builder.ToTable("SalesApps");
        builder.Property(a => a.NameAr).IsRequired().HasMaxLength(100);
        builder.Property(a => a.NameEn).HasMaxLength(100);
        builder.Property(a => a.Color).IsRequired().HasMaxLength(20);
        builder.Property(a => a.SettlementCycle).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesSettlementCycle.Weekly);
        builder.Property(a => a.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.Property(a => a.CreatedBy).HasMaxLength(450);
        builder.Property(a => a.UpdatedBy).HasMaxLength(450);
        builder.HasIndex(a => a.NameAr).IsUnique();

        builder.HasData(
            new SalesApp { Id = 1, NameAr = "طلبات", NameEn = "Talabat", Color = "orange", SettlementCycle = SalesSettlementCycle.Weekly, IsActive = true, SortOrder = 1, CreatedAt = SalesSeed.At },
            new SalesApp { Id = 2, NameAr = "المنيوس", NameEn = "Elmenus", Color = "purple", SettlementCycle = SalesSettlementCycle.BiWeekly, IsActive = true, SortOrder = 2, CreatedAt = SalesSeed.At },
            new SalesApp { Id = 3, NameAr = "مرسول", NameEn = "Mrsool", Color = "teal", SettlementCycle = SalesSettlementCycle.Monthly, IsActive = true, SortOrder = 3, CreatedAt = SalesSeed.At });
    }
}

public class SalesAppCommissionRateConfiguration : IEntityTypeConfiguration<SalesAppCommissionRate>
{
    public void Configure(EntityTypeBuilder<SalesAppCommissionRate> builder)
    {
        builder.ToTable("SalesAppCommissionRates");
        builder.Property(r => r.Rate).HasColumnType("decimal(5,2)");
        builder.Property(r => r.CreatedBy).HasMaxLength(450);
        builder.Property(r => r.UpdatedBy).HasMaxLength(450);
        builder.HasOne(r => r.App).WithMany(a => a.Rates).HasForeignKey(r => r.SalesAppId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => new { r.SalesAppId, r.EffectiveFrom }).IsUnique();

        builder.HasData(
            new SalesAppCommissionRate { Id = 1, SalesAppId = 1, Rate = 18m, EffectiveFrom = SalesSeed.RatesFrom, CreatedAt = SalesSeed.At },
            new SalesAppCommissionRate { Id = 2, SalesAppId = 2, Rate = 15m, EffectiveFrom = SalesSeed.RatesFrom, CreatedAt = SalesSeed.At },
            new SalesAppCommissionRate { Id = 3, SalesAppId = 3, Rate = 12m, EffectiveFrom = SalesSeed.RatesFrom, CreatedAt = SalesSeed.At });
    }
}

public class SalesPaymentMethodSettingConfiguration : IEntityTypeConfiguration<SalesPaymentMethodSetting>
{
    public void Configure(EntityTypeBuilder<SalesPaymentMethodSetting> builder)
    {
        builder.ToTable("SalesPaymentMethodSettings");
        builder.Property(s => s.Method).HasConversion<string>().HasMaxLength(20).HasDefaultValue(SalesPaymentMethod.Cash);
        builder.Property(s => s.IsActive).HasDefaultValue(true).HasSentinel(true);
        builder.HasIndex(s => s.Method).IsUnique();

        builder.HasData(
            new SalesPaymentMethodSetting { Id = 1, Method = SalesPaymentMethod.Cash, IsActive = true },
            new SalesPaymentMethodSetting { Id = 2, Method = SalesPaymentMethod.Card, IsActive = true },
            new SalesPaymentMethodSetting { Id = 3, Method = SalesPaymentMethod.InstaPay, IsActive = true },
            new SalesPaymentMethodSetting { Id = 4, Method = SalesPaymentMethod.Wallet, IsActive = true },
            new SalesPaymentMethodSetting { Id = 5, Method = SalesPaymentMethod.ViaApp, IsActive = true });
    }
}
