namespace BranchAudit.Domain.Enums;

// 2026-11-22: Inventory («المخزن»), phase 1. Every enum is stored as a string with its zero value as the
// explicit default (rule 5). Never reorder; add new values at the end.

/// <summary>The «Categories» column of the branch inventory sheet (FOOD / SEMI FINISH GOODS / BEVERAGE / PACKAGING /
/// CONSUMABLE / PRODUCTS).</summary>
public enum ItemCategory
{
    Food = 0,
    SemiFinishGoods = 1,
    Beverage = 2,
    Packaging = 3,
    Consumable = 4,
    Products = 5
}

/// <summary>A place that holds stock. Phase 1: one Warehouse («المخزن الرئيسي», seeded) + one Branch location per
/// branch, created on demand the first time a branch confirms a receipt.</summary>
public enum StockLocationKind
{
    Warehouse = 0,
    Branch = 1
}

/// <summary>Why a StockMovement happened. Inflows are positive, outflows negative (the sign is on the movement).</summary>
public enum StockMovementType
{
    /// <summary>+ goods received from a supplier into the warehouse.</summary>
    SupplierReceipt = 0,
    /// <summary>± count correction (reason required).</summary>
    Adjustment = 1,
    /// <summary>− damaged / expired.</summary>
    Wastage = 2,
    /// <summary>− the warehouse ships a branch order («تم الشحن»).</summary>
    RequestShipment = 3,
    /// <summary>+ the branch confirms what it actually received.</summary>
    RequestReceipt = 4,

    // 2026-11-28: phase 2 — the branch daily inventory sheet («جرد الفرع اليومي»), transfers, opening balances.
    // Every one of these is posted by BranchInventoryService / StockTransferService / OpeningBalanceService through
    // IStockLedgerService. A reversal (StockMovement.ReversalOfId set) carries the SAME type with the opposite sign.

    /// <summary>− the day's sales at the branch (manual in phase 2; BranchInventoryEntry.SalesSource).</summary>
    BranchSale = 5,
    /// <summary>− wastage «over stock».</summary>
    WastageOverStock = 6,
    /// <summary>− wastage «over production».</summary>
    WastageOverProduction = 7,
    /// <summary>− wastage «external damage».</summary>
    ExternalDamage = 8,
    /// <summary>− wastage «internal damage».</summary>
    InternalDamage = 9,
    /// <summary>− sent to another branch (StockTransfer), posted when the sender closes its day.</summary>
    TransferOut = 10,
    /// <summary>+ received from another branch, posted when the receiver confirms the transfer.</summary>
    TransferIn = 11,
    /// <summary>± Counted − Closing at day close, so the branch balance equals the physical count.</summary>
    CountAdjustment = 12,
    /// <summary>± the opening balance of an item at a location (first one &gt; 0; a replacement with a reason may be ±).</summary>
    OpeningBalance = 13
}

/// <summary>«طلب بضاعة» kind. Extra = a same-day additional order (a cutoff time only warns, never blocks).</summary>
public enum StockRequestKind
{
    Regular = 0,
    Bakery = 1,
    Extra = 2
}

public enum StockRequestPriority
{
    Normal = 0,
    Urgent = 1
}

/// <summary>
/// Draft → Submitted → Approved («قيد التجهيز») → Shipped («في الطريق») → Received | ReceivedWithDifferences;
/// plus Rejected (reason required) and Cancelled. Transitions ONLY through Application/Inventory/StockRequestRules.
/// </summary>
public enum StockRequestStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    Shipped = 3,
    Received = 4,
    ReceivedWithDifferences = 5,
    Rejected = 6,
    Cancelled = 7
}

/// <summary>What a StockRequestAttachment belongs to: the order itself, or the receipt (difference / damage photo).</summary>
public enum StockAttachmentPurpose
{
    Request = 0,
    Receipt = 1
}

// 2026-11-28: Inventory phase 2 — the branch daily inventory sheet and transfers between branches.

/// <summary>«جرد اليوم» of a branch: Open (draft entries, editable) → Closed (snapshot written, movements posted,
/// read-only). Reopen (UnlockBranchInventoryDay, reason required) = back to Open with linked reversal movements.</summary>
public enum BranchInventoryDayStatus
{
    Open = 0,
    Closed = 1
}

/// <summary>Where the «Sales» quantity of a daily entry came from. Phase 2: Manual only. EXTENSION POINT (phase 4):
/// a «Recipes» value appended here, filled from recorded sales × recipes — the source tells which rows to never
/// double count.</summary>
public enum BranchSalesSource
{
    Manual = 0,
    /// <summary>2026-12-01 (phase 4): the row also has recipe-based sales from the POS (SalesFromRecipes &gt; 0). The typed
    /// «Sales» column stays = «مبيعات مباشرة (بدون وصفة)».</summary>
    Recipe = 1
}

/// <summary>
/// A transfer between branches («تحويل»): Sent (TransferOut posted at the sender's day close) → Received |
/// ReceivedWithDifferences (TransferIn of the received quantity posted at the receiver). Cancelled = the sender's day was
/// reopened before the receiver confirmed (its TransferOut was reversed); the next close re-sends the same transfer.
/// Transitions ONLY through Application/Inventory/StockTransferRules (StockTransferService).
/// </summary>
public enum StockTransferStatus
{
    Sent = 0,
    Received = 1,
    ReceivedWithDifferences = 2,
    Cancelled = 3
}
