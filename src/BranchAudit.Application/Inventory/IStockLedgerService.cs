using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore.Storage;

namespace BranchAudit.Application.Inventory;

/// <summary>One stock change to post: signed <paramref name="Quantity"/> (+ in, − out) of an item at a location.
/// 2026-11-28: <paramref name="BusinessDate"/> = the day it belongs to (null = the current business day, Sales rule);
/// at a BRANCH location a day that is already Closed moves it to the next open business day. <paramref name="ReversalOfId"/>
/// = the movement a reversal cancels (same Type, opposite sign).</summary>
public sealed record StockPosting(int ItemId, int LocationId, decimal Quantity, StockMovementType Type,
    string? Note = null, string? Reference = null, int? StockRequestId = null,
    DateOnly? BusinessDate = null, int? BranchInventoryDayId = null, int? StockTransferId = null, int? ReversalOfId = null);

/// <summary>An outflow larger than what is on hand. Nothing is saved; the caller rolls back and shows the message.</summary>
public sealed class InsufficientStockException : Exception
{
    public InsufficientStockException(int itemId, decimal available, decimal wanted)
        : base($"Item {itemId}: {wanted} wanted, {available} available.")
    {
        ItemId = itemId;
        Available = available;
        Wanted = wanted;
    }

    public int ItemId { get; }
    public decimal Available { get; }
    public decimal Wanted { get; }
}

/// <summary>
/// 2026-11-22: Inventory — THE only writer of StockBalance. Every stock change is a StockMovement + the matching
/// balance update, in ONE Serializable transaction opened by <see cref="BeginAsync"/> (the caller adds its own changes,
/// e.g. the order's status, then SaveChanges + Commit). A balance row is read WITH (UPDLOCK, HOLDLOCK), so two
/// shipments of the same item queue up instead of both passing the check; an outflow that would go below zero throws
/// <see cref="InsufficientStockException"/> — it fails, it never goes negative. Implementation: Infrastructure.
/// </summary>
public interface IStockLedgerService
{
    /// <summary>Opens the Serializable transaction every stock write runs in.</summary>
    Task<IDbContextTransaction> BeginAsync(CancellationToken ct);

    /// <summary>The main warehouse («المخزن الرئيسي», seeded).</summary>
    Task<int> MainWarehouseIdAsync(CancellationToken ct);

    /// <summary>The branch's stock location — created (and saved) the first time. Call inside <see cref="BeginAsync"/>.</summary>
    Task<int> BranchLocationIdAsync(int branchId, CancellationToken ct);

    /// <summary>Adds one movement per posting and updates the balances (tracked; not saved). Must run inside
    /// <see cref="BeginAsync"/>'s transaction. Sign rules: SupplierReceipt / RequestReceipt / TransferIn &gt; 0;
    /// Wastage / RequestShipment / BranchSale / the four branch wastages / TransferOut &lt; 0; Adjustment ≠ 0 with a reason
    /// (Note); CountAdjustment / OpeningBalance ≠ 0; a reversal (ReversalOfId) = the opposite sign of its type.
    /// 2026-11-28: the never-negative check is on each balance AFTER the whole call (a day close posts the outflows and
    /// the count adjustment together), so a row may dip below zero between two postings of the same call, never after.
    /// BusinessDate: see <see cref="StockPosting"/>.</summary>
    Task<List<StockMovement>> PostAsync(IReadOnlyList<StockPosting> postings, string userId, CancellationToken ct);
}
