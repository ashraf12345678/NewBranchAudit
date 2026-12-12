using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-11-22: Inventory — a place that holds stock. Seeded: Id 1 «المخزن الرئيسي» (Warehouse, NOT a Branch).
/// Branch locations (Kind = Branch, BranchId unique) are created on demand by IStockLedgerService.
/// Extension point (multi-warehouse, out of scope): more Warehouse rows + StockRequest.FromLocationId.
/// </summary>
public class StockLocation : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public StockLocationKind Kind { get; set; } = StockLocationKind.Warehouse;
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// 2026-11-22: the current quantity of one item at one location (unique LocationId + ItemId), decimal(18,3) in the
/// item's UOM unit. Written ONLY by IStockLedgerService, together with the StockMovement that explains it, inside one
/// Serializable transaction. Never negative.
/// </summary>
public class StockBalance
{
    public int Id { get; set; }
    public int LocationId { get; set; }
    public StockLocation Location { get; set; } = null!;
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;
    public decimal Quantity { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 2026-11-22: the ledger — one row per stock change (signed Quantity: + in, − out). The StockBalance is the running
/// sum of these rows; <see cref="BalanceAfter"/> is the balance right after this movement. Append-only.
/// </summary>
public class StockMovement
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;
    public int LocationId { get; set; }
    public StockLocation Location { get; set; } = null!;
    public decimal Quantity { get; set; }
    public decimal BalanceAfter { get; set; }
    public StockMovementType Type { get; set; } = StockMovementType.SupplierReceipt;

    /// <summary>The branch order behind a RequestShipment / RequestReceipt movement.</summary>
    public int? StockRequestId { get; set; }
    public StockRequest? StockRequest { get; set; }

    /// <summary>Free reference typed by the user (supplier invoice no., …).</summary>
    public string? Reference { get; set; }

    /// <summary>Business day the movement belongs to (2026-11-28: the Sales business-day rule, SalesBusinessDay; a
    /// movement for a branch day that is already Closed lands on the next open business day — IStockLedgerService).</summary>
    public DateOnly BusinessDate { get; set; }

    /// <summary>2026-11-28: the «جرد اليوم» that posted it (sales / wastage / TransferOut / CountAdjustment).</summary>
    public int? BranchInventoryDayId { get; set; }
    /// <summary>2026-11-28: the transfer behind a TransferOut / TransferIn movement.</summary>
    public int? StockTransferId { get; set; }
    /// <summary>2026-11-28: set on a reversal (same Type, opposite sign) — the movement it cancels (reopen of a day).</summary>
    public int? ReversalOfId { get; set; }
    public StockMovement? ReversalOf { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
