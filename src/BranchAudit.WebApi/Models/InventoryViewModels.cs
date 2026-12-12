using BranchAudit.Application.Inventory;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-11-22: Inventory («المخزن»), phase 1 — view models of InventoryItems, Warehouse, StockRequests and StockInbox.

// ============================================================================ items

public class ItemsIndexViewModel
{
    public string? Q { get; set; }
    public int? SectionId { get; set; }
    public ItemCategory? Category { get; set; }
    /// <summary>active (default) / inactive / all.</summary>
    public string Status { get; set; } = "active";
    public bool NoErp { get; set; }

    public List<OptionItem> Sections { get; set; } = new();
    public List<ItemSectionGroup> Groups { get; set; } = new();
    public int Total { get; set; }
    public int Shown { get; set; }
    public int WithoutErp { get; set; }
}

public sealed record OptionItem(int Id, string Label);

public class ItemSectionGroup
{
    public int SectionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<ItemRow> Items { get; set; } = new();
}

public class ItemRow
{
    public int Id { get; set; }
    public string? ErpCode { get; set; }
    public string Name { get; set; } = string.Empty;
    public ItemCategory Category { get; set; }
    public string UomText { get; set; } = string.Empty;
    public string? PackLabel { get; set; }
    public decimal? PackSize { get; set; }
    public string? BaseUnit { get; set; }
    public decimal MinWarehouseQty { get; set; }
    public bool IsActive { get; set; }
}

public class ItemInput
{
    public int? Id { get; set; }
    public string? ErpCode { get; set; }
    public string? Name { get; set; }
    public string? NameEn { get; set; }
    public int? SectionId { get; set; }
    public ItemCategory Category { get; set; } = ItemCategory.Food;
    public string? UomText { get; set; }
    public decimal? MinWarehouseQty { get; set; }
    /// <summary>2026-11-28: default minimum at every branch (a branch may override it on «حدود الفروع»).</summary>
    public decimal? DefaultBranchMinQty { get; set; }
    public int? SortOrder { get; set; }
    // 2026-11-28 (menu & recipes): the unit bridge + cost — only read / written for cost editors (MenuAccess).
    public string? RecipeUnit { get; set; }
    public decimal? RecipeUnitsPerStockUnit { get; set; }
    public decimal? CostPerStockUnit { get; set; }
}

public class ItemEditViewModel
{
    public ItemInput Input { get; set; } = new();
    public bool IsActive { get; set; } = true;
    public List<OptionItem> Sections { get; set; } = new();
    /// <summary>What UomParser reads from the current UOM text (shown under the field).</summary>
    public UomParse? Uom { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
    // 2026-11-28 (menu & recipes)
    /// <summary>ManageProducts ∪ ViewMenuCosts — the unit bridge + cost fields are shown and saved.</summary>
    public bool CanEditCosts { get; set; }
    /// <summary>A bridge suggestion from the parsed UOM (MenuRules.SuggestBridge) — never applied without a click.</summary>
    public string? SuggestUnit { get; set; }
    public decimal? SuggestPerStockUnit { get; set; }
    public DateTime? CostChangedAt { get; set; }
    /// <summary>How many products use the item in their recipe.</summary>
    public int UsedInProducts { get; set; }
}

public class SectionsViewModel
{
    public List<SectionRow> Sections { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class SectionRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string? SourceKey { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public int ItemCount { get; set; }
}

public class ImportViewModel
{
    public InventoryImportReport? Report { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>What one import run did (the page shows it; nothing else stores it).</summary>
public class InventoryImportReport
{
    public string FileName { get; set; } = string.Empty;
    public int NamedRows { get; set; }
    public int BlankPlaceholders { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int Skipped { get; set; }
    public int SectionsCreated { get; set; }
    public List<ImportSectionCount> PerSection { get; set; } = new();
    /// <summary>Items in the sheet without an ERP code (row, name).</summary>
    public List<ImportRowNote> WithoutErp { get; set; } = new();
    /// <summary>UOM texts that were not fully parsed (text, issue, how many items).</summary>
    public List<ImportUomNote> UnparsedUoms { get; set; } = new();
    /// <summary>Rows that were skipped and why (duplicate code / name, no section, …).</summary>
    public List<ImportRowNote> SkippedRows { get; set; } = new();
    // 2026-11-28 (menu & recipes): the OPTIONAL columns «Recipe Unit» / «Recipe Units per UOM» / «Cost» (row-1 headers).
    public bool HasCostColumns { get; set; }
    /// <summary>The file has those columns but the importer may not edit costs — they were ignored.</summary>
    public bool CostColumnsIgnored { get; set; }
    public int BridgesSet { get; set; }
    public int CostsSet { get; set; }
    public List<ImportRowNote> CostNotes { get; set; } = new();
}

public sealed record ImportSectionCount(string Section, int Created, int Updated, int Unchanged, int Skipped);
public sealed record ImportRowNote(int Row, string Name, string Note);
public sealed record ImportUomNote(string UomText, string Issue, int Items);

// ============================================================================ warehouse

public class WarehouseViewModel
{
    public string? Q { get; set; }
    public int? SectionId { get; set; }
    public bool LowOnly { get; set; }

    public string WarehouseName { get; set; } = string.Empty;
    public bool CanManage { get; set; }
    public List<OptionItem> Sections { get; set; } = new();
    public List<WarehouseSectionGroup> Groups { get; set; } = new();
    public int ItemCount { get; set; }
    public int WithStock { get; set; }
    public int BelowMin { get; set; }

    /// <summary>Active items for the action forms' picker, grouped by section.</summary>
    public List<WarehouseSectionGroup> Picker { get; set; } = new();

    /// <summary>Which action form to re-open after a failed POST (receive / adjust / wastage).</summary>
    public string? OpenForm { get; set; }
    public StockActionInput? Action { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public class WarehouseSectionGroup
{
    public string Name { get; set; } = string.Empty;
    public List<WarehouseRow> Items { get; set; } = new();
}

public class WarehouseRow
{
    public int ItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ErpCode { get; set; }
    public string UomText { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal Min { get; set; }
    public bool BelowMin { get; set; }
}

/// <summary>One warehouse action. Receive / Wastage: Quantity &gt; 0. Adjust: Counted = the quantity found by the count.</summary>
public class StockActionInput
{
    public int? ItemId { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? Counted { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
}

public class MovementsViewModel
{
    public int? ItemId { get; set; }
    public StockMovementType? Type { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public string? ItemName { get; set; }
    public List<WarehouseSectionGroup> Picker { get; set; } = new();
    public List<MovementRow> Rows { get; set; } = new();
    public int Limit { get; set; }
}

public class MovementRow
{
    public DateTime CreatedAt { get; set; }
    public DateOnly BusinessDate { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string UomText { get; set; } = string.Empty;
    public StockMovementType Type { get; set; }
    public decimal Quantity { get; set; }
    public decimal BalanceAfter { get; set; }
    public int? StockRequestId { get; set; }
    public string? RequestNumber { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public string UserName { get; set; } = string.Empty;
}

// ============================================================================ branch order («طلب بضاعة»)

public class StockRequestInput
{
    public int? Id { get; set; }
    public int BranchId { get; set; }
    public StockRequestKind Kind { get; set; } = StockRequestKind.Regular;
    public StockRequestPriority Priority { get; set; } = StockRequestPriority.Normal;
    public DateOnly? NeededBy { get; set; }
    public string? Notes { get; set; }
    /// <summary>itemId → requested quantity (0 / empty = not in the basket).</summary>
    public Dictionary<int, decimal?> Qty { get; set; } = new();
    /// <summary>"draft" or "submit".</summary>
    public string? Intent { get; set; }
}

public class StockRequestEditViewModel
{
    public int? Id { get; set; }
    public string? Number { get; set; }
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public List<OptionItem> Branches { get; set; } = new();
    public StockRequestInput Input { get; set; } = new();
    public List<BasketSection> Sections { get; set; } = new();
    public int ItemCount { get; set; }
    public List<AttachmentView> Attachments { get; set; } = new();
    public string ExtraCutoff { get; set; } = "12:00";
    public bool AfterExtraCutoff { get; set; }
    public DateTime BusinessNow { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
    public bool HasBranch { get; set; } = true;
}

public class BasketSection
{
    public int SectionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<BasketItem> Items { get; set; } = new();
}

public class BasketItem
{
    public int ItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ErpCode { get; set; }
    public string UomText { get; set; } = string.Empty;

    // 2026-11-28 (phase 2): the branch's balance + its minimum (BranchInventoryQueries) → «رصيد الفرع» / «الحد الأدنى» /
    // «الحالة» (تحت الحد / كافٍ) and the «أضف كل الأصناف تحت الحد» button. BranchMin null = no minimum set.
    public decimal? BranchBalance { get; set; }
    public decimal? BranchMin { get; set; }
    public bool IsBelowMin => BranchMin is decimal m && StockRequestQueries.IsBelowMin(BranchBalance ?? 0, m);
    /// <summary>Enough to reach the minimum (0 when not below).</summary>
    public decimal SuggestedQty => BranchMin is decimal m ? BranchInventoryQueries.SuggestedToMin(BranchBalance ?? 0, m) : 0;
}

public class StockRequestListViewModel
{
    /// <summary>open (default) / shipped / done / draft / all.</summary>
    public string Tab { get; set; } = "open";
    public int? BranchId { get; set; }
    public List<OptionItem> Branches { get; set; } = new();
    public Dictionary<string, int> TabCounts { get; set; } = new();
    public List<StockRequestRow> Rows { get; set; } = new();
    public bool CanCreate { get; set; }
}

public class StockRequestRow
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public StockRequestKind Kind { get; set; }
    public StockRequestPriority Priority { get; set; }
    public StockRequestStatus Status { get; set; }
    public int Lines { get; set; }
    public DateOnly? NeededBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool AfterExtraCutoff { get; set; }
    public bool CanEdit { get; set; }
    public bool CanReceive { get; set; }
}

/// <summary>What the signed-in user may do on one order right now (status × permission × branch scope).</summary>
public class StockRequestAccess
{
    public bool CanView { get; set; }
    public bool CanEdit { get; set; }
    public bool CanCancel { get; set; }
    public bool CanApprove { get; set; }
    public bool CanReject { get; set; }
    public bool CanShip { get; set; }
    public bool CanReceive { get; set; }
    public bool IsWarehouse { get; set; }
}

public class StockRequestDetailsViewModel
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public StockRequestKind Kind { get; set; }
    public StockRequestPriority Priority { get; set; }
    public StockRequestStatus Status { get; set; }
    public DateOnly? NeededBy { get; set; }
    public string? Notes { get; set; }
    public string? ReceiptNote { get; set; }
    public string? RejectReason { get; set; }
    public bool AfterExtraCutoff { get; set; }
    public List<TimelineStep> Timeline { get; set; } = new();
    public List<RequestLineView> Lines { get; set; } = new();
    public List<AttachmentView> Attachments { get; set; } = new();
    public StockRequestAccess Access { get; set; } = new();
    public string? ReturnUrl { get; set; }
    public List<string> ErrorMessages { get; set; } = new();

    // receive page summary
    public int MatchingLines { get; set; }
    public int DifferenceLines { get; set; }
    public List<RequestLineView> PendingLines { get; set; } = new();
}

public sealed record TimelineStep(string Label, string? When, string? Who, string State);

public class RequestLineView
{
    public int LineId { get; set; }
    public int ItemId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string UomText { get; set; } = string.Empty;
    public decimal Requested { get; set; }
    public decimal? Approved { get; set; }
    public decimal? Sent { get; set; }
    public decimal? Received { get; set; }
    public string? Note { get; set; }
    public bool IsDamaged { get; set; }
    /// <summary>Main-warehouse quantity on hand (inbox panel).</summary>
    public decimal Available { get; set; }
    public decimal Pending => StockRequestRules.Pending(Requested, Approved, Sent);
}

public sealed record AttachmentView(int Id, string FileName, string Url, bool IsImage, StockAttachmentPurpose Purpose, string Uploaded);

public class ReceiveInput
{
    /// <summary>lineId → received (usable) quantity.</summary>
    public Dictionary<int, decimal?> Received { get; set; } = new();
    public Dictionary<int, string?> Note { get; set; } = new();
    public Dictionary<int, bool> Damaged { get; set; } = new();
    public string? ReceiptNote { get; set; }
}

// ============================================================================ warehouse inbox («طلبات الفروع»)

public class StockInboxViewModel
{
    /// <summary>new / preparing / shipped / received / rejected.</summary>
    public string Tab { get; set; } = "new";
    public Services.InboxKpis Kpis { get; set; } = new(0, 0, 0, null, 0, 0, 0);
    public Dictionary<string, int> TabCounts { get; set; } = new();
    public List<StockRequestRow> Rows { get; set; } = new();
    public int? SelectedId { get; set; }
    public StockRequestDetailsViewModel? Panel { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
}
