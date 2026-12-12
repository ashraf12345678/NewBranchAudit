using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// 2026-11-28: Inventory phase 2 — view models of «جرد اليوم», «سجل الجرد», «تحويلات واردة», «الرصيد الافتتاحي»,
// «ملخص الشهر», «تقرير الطلبات والاستلام» and «حدود الفروع». Every number comes from a service; views only format.

/// <summary>One per-row AJAX save of «جرد اليوم» (JSON body, antiforgery header).</summary>
public class BranchInventoryEntryInput
{
    public int BranchId { get; set; }
    public DateOnly Date { get; set; }
    public int ItemId { get; set; }
    public decimal? Sales { get; set; }
    public decimal? WastageOverStock { get; set; }
    public decimal? WastageOverProduction { get; set; }
    public decimal? ExternalDamage { get; set; }
    public decimal? InternalDamage { get; set; }
    public decimal? TransferQty { get; set; }
    public int? TransferToBranchId { get; set; }
    public decimal? CountedQty { get; set; }
    public string? WastageReason { get; set; }
    public string? Note { get; set; }
    public bool NegativeConfirmed { get; set; }
}

public class BranchInventorySheetViewModel
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public List<OptionItem> Branches { get; set; } = new();
    public DateOnly Date { get; set; }
    public DateOnly BusinessToday { get; set; }
    public bool DayExists { get; set; }
    public BranchInventoryDayStatus Status { get; set; }
    public string? ClosedByName { get; set; }
    public DateTime? ClosedAt { get; set; }
    public List<ReopenLogRow> Reopens { get; set; } = new();

    public bool CanEdit { get; set; }
    public bool CanClose { get; set; }
    /// <summary>Why the day can't be closed (earlier open days, future day …); null when it can or the user can't edit.</summary>
    public string? CloseBlockedReason { get; set; }
    public bool CanReopen { get; set; }
    public string? ReopenBlockedReason { get; set; }

    /// <summary>Past days of this branch still open («أيام مفتوحة»), oldest first.</summary>
    public List<DateOnly> OpenPastDays { get; set; } = new();
    /// <summary>Other branches a transfer can go to.</summary>
    public List<OptionItem> TransferTargets { get; set; } = new();
    public List<OptionItem> Sections { get; set; } = new();
    public List<BranchInventoryRow> Rows { get; set; } = new();

    public int UncountedWithActivity { get; set; }
    public int CountedItems { get; set; }
    public int VarianceItems { get; set; }
    public decimal TotalWastage { get; set; }

    // 2026-12-01 (phase 4): recipe-based sales from the POS
    /// <summary>Ingredients the day's POS orders need but that can't be computed («غير محسوب»: no confirmed unit bridge / inactive).</summary>
    public List<RecipeProblemView> RecipeNotComputed { get; set; } = new();
    /// <summary>Paid POS lines read for the day / how many of them had no recipe (direct sales).</summary>
    public int PosSoldLines { get; set; }
    public int PosLinesWithoutRecipe { get; set; }
    /// <summary>Some lines used the CURRENT recipe (no RecipeVersion existed at sale time).</summary>
    public bool UsedCurrentRecipe { get; set; }
    /// <summary>The day has paid POS orders but no recipe sales at all (no recipes / bridges yet) — a warning, never a block.</summary>
    public bool PosWithoutRecipeSales => PosSoldLines > 0 && Rows.All(r => r.SalesFromRecipes == 0);
    public List<string> ErrorMessages { get; set; } = new();
    public string? Message { get; set; }
}

public sealed record ReopenLogRow(string By, string When, string Reason);

public class BranchInventoryRow
{
    public int ItemId { get; set; }
    public int SectionId { get; set; }
    public string SectionName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ErpCode { get; set; }
    public string UomText { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public decimal Opening { get; set; }
    public decimal Ordered { get; set; }
    public decimal Received { get; set; }
    public decimal TransferIn { get; set; }
    /// <summary>Typed «مبيعات مباشرة (بدون وصفة)» (2026-12-01: renamed meaning; same column).</summary>
    public decimal Sales { get; set; }
    /// <summary>2026-12-01 (phase 4): «مبيعات الوصفات» — POS orders × recipes, read-only (live while Open, the snapshot once closed).</summary>
    public decimal SalesFromRecipes { get; set; }
    /// <summary>«التفصيل»: which products produced <see cref="SalesFromRecipes"/>.</summary>
    public List<RecipeSourceView> RecipeSources { get; set; } = new();
    public decimal WastageOverStock { get; set; }
    public decimal WastageOverProduction { get; set; }
    public decimal ExternalDamage { get; set; }
    public decimal InternalDamage { get; set; }
    public decimal TransferQty { get; set; }
    public int? TransferToBranchId { get; set; }
    public string? TransferToBranchName { get; set; }
    public decimal? Counted { get; set; }
    public decimal Closing { get; set; }
    public decimal? Variance { get; set; }
    public string? WastageReason { get; set; }
    public string? Note { get; set; }
    public bool NegativeConfirmed { get; set; }

    /// <summary>«له حركة / رصيد»: anything non-zero on the row.</summary>
    public bool HasActivity { get; set; }
    public decimal TotalWastage => WastageOverStock + WastageOverProduction + ExternalDamage + InternalDamage;
}

/// <summary>The JSON answer of a per-row save.</summary>
public sealed record BranchInventorySaveResult(bool Ok, string? Error, decimal Closing, decimal? Variance, List<string> Warnings, string SavedAt);

public class BranchInventoryHistoryViewModel
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public List<OptionItem> Branches { get; set; } = new();
    public DateOnly Month { get; set; }
    public List<BranchInventoryHistoryRow> Rows { get; set; } = new();
}

public class BranchInventoryHistoryRow
{
    public DateOnly Date { get; set; }
    public bool Exists { get; set; }
    public BranchInventoryDayStatus Status { get; set; }
    public int Items { get; set; }
    public int Counted { get; set; }
    public int WithVariance { get; set; }
    public decimal WastageOverStock { get; set; }
    public decimal WastageOverProduction { get; set; }
    public decimal ExternalDamage { get; set; }
    public decimal InternalDamage { get; set; }
    public string? ClosedBy { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int Reopens { get; set; }
}

// ---------------------------------------------------------------- transfers

public class StockTransferListViewModel
{
    /// <summary>incoming (default) / done / sent.</summary>
    public string Tab { get; set; } = "incoming";
    public List<StockTransferRow> Rows { get; set; } = new();
    public Dictionary<string, int> TabCounts { get; set; } = new();
}

public class StockTransferRow
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public string FromBranch { get; set; } = string.Empty;
    public string ToBranch { get; set; } = string.Empty;
    public DateOnly BusinessDate { get; set; }
    public StockTransferStatus Status { get; set; }
    public int Lines { get; set; }
    public decimal TotalSent { get; set; }
    public DateTime? SentAt { get; set; }
    public bool CanReceive { get; set; }
}

public class StockTransferDetailsViewModel
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public int FromBranchId { get; set; }
    public string FromBranch { get; set; } = string.Empty;
    public string ToBranch { get; set; } = string.Empty;
    public DateOnly BusinessDate { get; set; }
    public StockTransferStatus Status { get; set; }
    public string? SentBy { get; set; }
    public DateTime? SentAt { get; set; }
    public string? ReceivedBy { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public string? ReceiptNote { get; set; }
    public bool CanReceive { get; set; }
    public List<StockTransferLineView> Lines { get; set; } = new();
    public List<AttachmentView> Attachments { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class StockTransferLineView
{
    public int LineId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ErpCode { get; set; }
    public string UomText { get; set; } = string.Empty;
    public decimal Sent { get; set; }
    public decimal? Received { get; set; }
    public string? Note { get; set; }
    public bool IsDamaged { get; set; }
}

/// <summary>«تأكيد استلام التحويل» — same shape as the order receipt (ReceiveInput).</summary>
public class StockTransferReceiveInput
{
    public Dictionary<int, decimal?> Received { get; set; } = new();
    public Dictionary<int, bool> Damaged { get; set; } = new();
    public Dictionary<int, string?> Note { get; set; } = new();
    public string? ReceiptNote { get; set; }
}

// ---------------------------------------------------------------- opening balances

public class OpeningBalanceViewModel
{
    /// <summary>0 = the main warehouse; else a branch id.</summary>
    public int Target { get; set; }
    public List<OptionItem> Targets { get; set; } = new();
    /// <summary>«opening» (the Opening column, G) or «soh» (Stock On Hand, K).</summary>
    public string Column { get; set; } = "opening";
    public OpeningBalancePreview? Preview { get; set; }
    /// <summary>The previewed rows, protected (IDataProtector) — posted back by «تطبيق».</summary>
    public string? Payload { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
    public string? Message { get; set; }
    /// <summary>Branch targets that already have a closed day (refused).</summary>
    public HashSet<int> LockedBranches { get; set; } = new();
}

public class OpeningBalancePreview
{
    public string TargetName { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public List<OpeningBalancePreviewRow> Matched { get; set; } = new();
    public List<OpeningBalancePreviewRow> Unmatched { get; set; } = new();
    public List<OpeningBalancePreviewRow> Invalid { get; set; } = new();
    /// <summary>Matched rows whose item already has an OpeningBalance at this location (applied only with «استبدال» + reason).</summary>
    public int AlreadyOpened { get; set; }
    public int ZeroRows { get; set; }
}

public class OpeningBalancePreviewRow
{
    public int Row { get; set; }
    public string? ErpCode { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? RawValue { get; set; }
    public decimal Quantity { get; set; }
    public int? ItemId { get; set; }
    public decimal? ExistingOpening { get; set; }
    public string? Issue { get; set; }
}

// ---------------------------------------------------------------- reports

public class InventoryMonthlyFilter
{
    /// <summary>0 = every branch in scope (QM / CEO / Ops).</summary>
    public int BranchId { get; set; }
    public DateOnly Month { get; set; }
    public int? SectionId { get; set; }
    public string? Q { get; set; }
    /// <summary>«له حركة» only.</summary>
    public bool Moved { get; set; }
}

public class InventoryMonthlyViewModel
{
    public InventoryMonthlyFilter Filter { get; set; } = new();
    public List<OptionItem> Branches { get; set; } = new();
    public bool CanPickAll { get; set; }
    public List<OptionItem> Sections { get; set; } = new();
    public InventoryMonthlyReport Report { get; set; } = new();
}

public class InventoryMonthlyReport
{
    public string Scope { get; set; } = string.Empty;
    public int ClosedDays { get; set; }
    public List<InventoryMonthlySection> Sections { get; set; } = new();
    public InventoryMonthlyTotals Totals { get; set; } = new();
}

public class InventoryMonthlySection
{
    public string Name { get; set; } = string.Empty;
    public List<InventoryMonthlyRow> Rows { get; set; } = new();
}

public class InventoryMonthlyTotals
{
    public decimal Ordered { get; set; }
    public decimal Received { get; set; }
    /// <summary>Direct sales «مبيعات مباشرة (بدون وصفة)».</summary>
    public decimal Sales { get; set; }
    /// <summary>2026-12-01 (phase 4): «مبيعات الوصفات» (closed snapshots; null on old days = 0).</summary>
    public decimal SalesFromRecipes { get; set; }
    public decimal WastageOverStock { get; set; }
    public decimal WastageOverProduction { get; set; }
    public decimal ExternalDamage { get; set; }
    public decimal InternalDamage { get; set; }
    public decimal TransferOut { get; set; }
    public decimal TransferIn { get; set; }
    public decimal Variance { get; set; }
    public decimal Opening { get; set; }
    public decimal Closing { get; set; }
}

public class InventoryMonthlyRow : InventoryMonthlyTotals
{
    public int No { get; set; }
    public string? ErpCode { get; set; }
    public string Name { get; set; } = string.Empty;
    public ItemCategory Category { get; set; }
    public string UomText { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public bool HasActivity { get; set; }
}

public class InventoryOrdersViewModel
{
    public int BranchId { get; set; }
    public DateOnly Month { get; set; }
    public List<OptionItem> Branches { get; set; } = new();
    public InventoryOrdersReport Report { get; set; } = new();
}

public class InventoryOrdersReport
{
    public string BranchName { get; set; } = string.Empty;
    public List<InventoryOrderColumn> Orders { get; set; } = new();
    public List<InventoryOrdersRow> Rows { get; set; } = new();
}

public sealed record InventoryOrderColumn(int RequestId, string Number, DateOnly Day, StockRequestKind Kind, StockRequestStatus Status);

public class InventoryOrdersRow
{
    public int No { get; set; }
    public string? ErpCode { get; set; }
    public string Name { get; set; } = string.Empty;
    public ItemCategory Category { get; set; }
    public string UomText { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    /// <summary>Per order (RequestId): ordered / sent / received / variance (= received − sent, like the workbook).</summary>
    public Dictionary<int, InventoryOrderCell> Cells { get; set; } = new();
    public decimal TotalOrdered => Cells.Values.Sum(c => c.Ordered);
    public decimal TotalSent => Cells.Values.Sum(c => c.Sent ?? 0);
    public decimal TotalReceived => Cells.Values.Sum(c => c.Received ?? 0);
    public decimal TotalVariance => Cells.Values.Sum(c => c.Variance ?? 0);
}

public sealed record InventoryOrderCell(decimal Ordered, decimal? Sent, decimal? Received)
{
    /// <summary>Received − sent (the workbook's receipt-confirmation formula); null until received.</summary>
    public decimal? Variance => Received is decimal r ? r - (Sent ?? 0) : null;
}

// ---------------------------------------------------------------- branch minimums

public class BranchMinimumsViewModel
{
    public int BranchId { get; set; }
    public List<OptionItem> Branches { get; set; } = new();
    public List<BranchMinimumRow> Rows { get; set; } = new();
    public string? Message { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public class BranchMinimumRow
{
    public int ItemId { get; set; }
    public string SectionName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? ErpCode { get; set; }
    public string UomText { get; set; } = string.Empty;
    public decimal DefaultMin { get; set; }
    public decimal? Override { get; set; }
    public decimal Balance { get; set; }
}

/// <summary>2026-12-01 (phase 4): one product behind a row's «مبيعات الوصفات» (the «التفصيل» popover). Quantity in the
/// item's RECIPE unit; <see cref="CurrentRecipe"/> = sold before any RecipeVersion existed (the current recipe was used).</summary>
public sealed record RecipeSourceView(string Product, string Size, int Sold, string RecipeQty, bool CurrentRecipe);

/// <summary>2026-12-01 (phase 4): an ingredient that can't be computed («غير محسوب») and the products that need it.</summary>
public sealed record RecipeProblemView(int ItemId, string Item, string Problem, string Products);
