using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-10-21: Sales («المبيعات») — view models of SalesSettings / SalesEntry / SalesDaily / SalesSummary.

// ============================================================ settings

public class SalesSettingsViewModel
{
    public List<SalesAppRow> Apps { get; set; } = new();
    public List<(SalesPaymentMethod Method, bool IsActive)> PaymentMethods { get; set; } = new();
    public DateOnly Today { get; set; }

    /// <summary>The drawer's form (re-shown with errors after a failed save; null = closed).</summary>
    public SalesAppForm? Form { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public class SalesAppRow
{
    public int Id { get; set; }
    public string NameAr { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string Color { get; set; } = "orange";
    public SalesSettlementCycle SettlementCycle { get; set; }
    public bool IsActive { get; set; }
    public decimal? CurrentRate { get; set; }
    public decimal? NextRate { get; set; }
    public DateOnly? NextRateFrom { get; set; }
    public bool HasSales { get; set; }
}

public class SalesAppForm
{
    public int? Id { get; set; }
    public string? NameAr { get; set; }
    public string? NameEn { get; set; }
    public decimal? Rate { get; set; }
    public string? Color { get; set; }
    public SalesSettlementCycle SettlementCycle { get; set; }

    /// <summary>yyyy-MM-dd; default = today.</summary>
    public string? EffectiveFrom { get; set; }
}

// ============================================================ entry («تسجيل الشيفت», 2026-10-24: per shift, by the cashier)

/// <summary>What the shift form posts (SalesEntry/Save). Blank numbers = 0. The DeliveryApps channel and the ViaApp
/// payment are never read from here — the server recomputes them from <see cref="Apps"/>.</summary>
public class SalesEntryInput
{
    public int BranchId { get; set; }
    public SalesShift? Shift { get; set; }
    public decimal? Gross { get; set; }
    public decimal? Tax { get; set; }
    public int? Orders { get; set; }
    public decimal? Discounts { get; set; }
    public int? VoidCount { get; set; }
    public decimal? VoidAmount { get; set; }
    public string? Notes { get; set; }
    public SalesEntrySource Source { get; set; }

    /// <summary>"draft" or "close" («تقفيل الشيفت»).</summary>
    public string? Intent { get; set; }

    public List<SalesAmountInput> Channels { get; set; } = new();
    public List<SalesAppInput> Apps { get; set; } = new();
    public List<SalesAmountInput> Payments { get; set; } = new();
}

/// <summary>A channel or payment-method row: Key = the enum name.</summary>
public class SalesAmountInput
{
    public string? Key { get; set; }
    public decimal? Amount { get; set; }
    public int? Orders { get; set; }
}

public class SalesAppInput
{
    public int SalesAppId { get; set; }
    public decimal? Amount { get; set; }
    public int? Orders { get; set; }
}

/// <summary>One of the day's three shift chips on the cashier page.</summary>
public sealed record SalesShiftChip(SalesShift Shift, SalesShiftStatus? Status, string? CashierName, bool IsMine);

public class SalesEntryViewModel
{
    public bool HasBranch { get; set; } = true;
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? BranchCode { get; set; }
    public List<SalesBranchOption> Branches { get; set; } = new();

    /// <summary>The sales business day (before the night cutoff = yesterday).</summary>
    public DateOnly BusinessDay { get; set; }
    public string CashierName { get; set; } = string.Empty;

    public List<SalesShiftChip> ShiftChips { get; set; } = new();
    /// <summary>The shift shown in the form (null = every shift is taken by someone else / the day is approved).</summary>
    public SalesShift? Shift { get; set; }
    public int? ShiftEntryId { get; set; }
    public SalesShiftStatus ShiftStatus { get; set; }
    public bool DayApproved { get; set; }
    public bool IsLocked => DayApproved || ShiftStatus == SalesShiftStatus.Closed || Shift is null || PosLocked;

    /// <summary>2026-12-01 (POS): the branch uses «نقطة البيع» — its shifts are opened and closed there.</summary>
    public bool UsesPos { get; set; }
    /// <summary>The shown shift is POS-managed, or it would be a NEW shift of a POS branch → read-only here (the lines come from the POS).</summary>
    public bool PosLocked { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ReturnNote { get; set; }
    public string? ReturnedByName { get; set; }

    /// <summary>The values shown in the form (the saved shift, or what was posted when a save failed).</summary>
    public SalesEntryInput Input { get; set; } = new();

    /// <summary>Active apps + any app already on the shift (rate = the one effective on the business day; null = no rate yet).</summary>
    public List<SalesEntryAppOption> Apps { get; set; } = new();
    public List<SalesPaymentMethod> PaymentMethods { get; set; } = new();
    public List<SalesAttachmentView> Attachments { get; set; } = new();

    public MoneySettings Money { get; set; } = new("", "", 0m);
    public List<string> ErrorMessages { get; set; } = new();

    /// <summary>The shift checks of the shown values (server side, same rule as the JS).</summary>
    public IReadOnlyList<BranchAudit.Application.Sales.SalesEntryChecks.Result> Checks { get; set; } =
        Array.Empty<BranchAudit.Application.Sales.SalesEntryChecks.Result>();
}

public class SalesEntryAppOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = "orange";
    public decimal? Rate { get; set; }
}

public class SalesAttachmentView
{
    public int Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public bool IsImage { get; set; }
    public string Size { get; set; } = string.Empty;
    public string UploadedAt { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public bool CanDelete { get; set; }
}

// ============================================================ daily («المبيعات اليومية») / summary («ملخص المبيعات»)

public class SalesDailyViewModel
{
    public SalesFilter Filter { get; set; } = new();
    public List<SalesBranchOption> Branches { get; set; } = new();
    /// <summary>Null = the caller has no branch in scope (empty state).</summary>
    public SalesDailyData? Data { get; set; }
    public MoneySettings Money { get; set; } = new("", "", 0m);
    public bool IsBusinessDay { get; set; }
    public bool CanEnter { get; set; }
    public bool CanUnlock { get; set; }
    /// <summary>2026-10-24: the caller holds ApproveSalesDay for this branch (approve the day / return a shift).</summary>
    public bool CanApprove { get; set; }
}

public class SalesSummaryViewModel
{
    public SalesFilter Filter { get; set; } = new();
    public List<SalesBranchOption> Branches { get; set; } = new();
    public SalesSummaryData Data { get; set; } = new();
    public MoneySettings Money { get; set; } = new("", "", 0m);
}

/// <summary>Model of Views/Shared/_SalesKpis.cshtml.</summary>
public class SalesKpisPartial
{
    public SalesKpis Current { get; set; } = new();
    public SalesKpis Previous { get; set; } = new();
    public MoneySettings Money { get; set; } = new("", "", 0m);
    /// <summary>«مقارنة بأمس» / «مقارنة بمايو».</summary>
    public string CompareLabel { get; set; } = string.Empty;
    /// <summary>Summary only: the daily series as a JSON array (sparkline), null = none.</summary>
    public string? GrossSpark { get; set; }
    public string? OrdersSpark { get; set; }
    public bool Crossed { get; set; }
}

/// <summary>Model of Views/Shared/_SalesTabs.cshtml (channel tabs + app chips; links back to the page's Index).</summary>
public class SalesTabsPartial
{
    public SalesFilter Filter { get; set; } = new();
    public List<SalesTab> Tabs { get; set; } = new();
    public List<SalesChip> Chips { get; set; } = new();
    public string IndexBase { get; set; } = string.Empty;
}
