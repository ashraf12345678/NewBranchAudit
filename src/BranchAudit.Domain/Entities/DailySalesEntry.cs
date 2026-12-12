using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-21 (reworked 2026-10-24 to the shift grain): Sales («المبيعات») — one branch's business day (unique
/// BranchId + BusinessDate). It holds up to three <see cref="SalesShiftEntry"/> rows (one per shift, each logged and
/// closed by that shift's cashier); the day's numbers are the SUM of its shifts (never stored twice).
/// Status: Draft until the branch manager approves the day (ApproveSalesDay) — every opened shift must be closed first.
/// Approved = locked; a QualityManager can unlock it (UnlockedBy/At = the last unlock). CreatedBy (BaseEntity) = the
/// user whose first save created the day.
/// </summary>
public class DailySalesEntry : BaseEntity
{
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    public DateOnly BusinessDate { get; set; }
    public SalesEntryStatus Status { get; set; } = SalesEntryStatus.Draft;

    /// <summary>Optional note of the branch manager when approving the day.</summary>
    public string? Notes { get; set; }

    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? UnlockedBy { get; set; }
    public DateTime? UnlockedAt { get; set; }

    public ICollection<SalesShiftEntry> Shifts { get; set; } = new List<SalesShiftEntry>();
}

/// <summary>
/// 2026-10-24: one shift of a branch day, logged by ONE cashier (a system user whose position holds EnterSales) at the
/// end of the shift. Unique (DailySalesEntryId, Shift). Open = the cashier's draft (also after the branch manager returns
/// it, with ReturnNote); Closed = «تقفيل الشيفت» — allowed only when the SalesEntryChecks pass, then locked for the cashier.
/// Gross includes tax (= the POS "Gross Sales"). The app lines carry a snapshot of the commission rate effective on the
/// day's BusinessDate (Application/Sales/SalesCommission).
/// </summary>
public class SalesShiftEntry : BaseEntity
{
    public int DailySalesEntryId { get; set; }
    public DailySalesEntry Day { get; set; } = null!;

    public SalesShift Shift { get; set; } = SalesShift.Morning;
    public SalesShiftStatus Status { get; set; } = SalesShiftStatus.Open;
    public SalesEntrySource Source { get; set; } = SalesEntrySource.Manual;

    /// <summary>The cashier (ApplicationUser.Id) who owns this shift — nobody else can write it.</summary>
    public string CashierUserId { get; set; } = string.Empty;

    /// <summary>إجمالي مبيعات الشيفت (شامل الضريبة).</summary>
    public decimal Gross { get; set; }
    public decimal Tax { get; set; }
    public int Orders { get; set; }
    public decimal Discounts { get; set; }
    public int VoidCount { get; set; }
    public decimal VoidAmount { get; set; }
    public string? Notes { get; set; }

    public DateTime? ClosedAt { get; set; }
    public string? ReturnedBy { get; set; }
    public DateTime? ReturnedAt { get; set; }
    public string? ReturnNote { get; set; }

    public ICollection<DailySalesChannelLine> ChannelLines { get; set; } = new List<DailySalesChannelLine>();
    public ICollection<DailySalesAppLine> AppLines { get; set; } = new List<DailySalesAppLine>();
    public ICollection<DailySalesPaymentLine> PaymentLines { get; set; } = new List<DailySalesPaymentLine>();
    public ICollection<SalesAttachment> Attachments { get; set; } = new List<SalesAttachment>();
}

/// <summary>One channel's amount + orders for the shift. The DeliveryApps row = the sum of the app lines.</summary>
public class DailySalesChannelLine
{
    public int Id { get; set; }
    public int SalesShiftEntryId { get; set; }
    public SalesShiftEntry ShiftEntry { get; set; } = null!;
    public SalesChannel Channel { get; set; } = SalesChannel.DineIn;
    public decimal Amount { get; set; }
    public int Orders { get; set; }
}

/// <summary>
/// One delivery app's sales for the shift. CommissionRate = the app's rate (percent, 18 = 18%) effective on the
/// day's BusinessDate, copied when the line is saved; CommissionAmount = SalesCommission.Commission(Amount, rate),
/// stored. Editing an app's rate later never changes these rows.
/// </summary>
public class DailySalesAppLine
{
    public int Id { get; set; }
    public int SalesShiftEntryId { get; set; }
    public SalesShiftEntry ShiftEntry { get; set; } = null!;
    public int SalesAppId { get; set; }
    public SalesApp App { get; set; } = null!;
    public decimal Amount { get; set; }
    public int Orders { get; set; }
    public decimal CommissionRate { get; set; }
    public decimal CommissionAmount { get; set; }
}

/// <summary>One payment method's amount + orders for the shift. The ViaApp row = the sum of the app lines.</summary>
public class DailySalesPaymentLine
{
    public int Id { get; set; }
    public int SalesShiftEntryId { get; set; }
    public SalesShiftEntry ShiftEntry { get; set; } = null!;
    public SalesPaymentMethod Method { get; set; } = SalesPaymentMethod.Cash;
    public decimal Amount { get; set; }
    public int Orders { get; set; }
}
