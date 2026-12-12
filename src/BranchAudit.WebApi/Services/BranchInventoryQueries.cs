using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>The read-only (auto-fed) part of one row of «جرد اليوم».</summary>
public sealed record BranchDayFeed(decimal Opening, decimal Ordered, decimal Received, decimal TransferIn);

/// <summary>
/// 2026-11-28: Inventory phase 2 — the shared reads of the branch daily inventory (one place): the auto-fed columns of an
/// open day (Opening / Ordered / Received), the branch's inventory start, the days still open, branch balances and the
/// effective branch minimums. Used by «جرد اليوم», the close, the opening-balance upload, «طلب بضاعة», the BranchHome card
/// and the sidebar badges. Business day = the Sales rule (SalesBusinessDay) everywhere.
/// </summary>
public static class BranchInventoryQueries
{
    /// <summary>How far back «أيام مفتوحة» looks (a branch that never closed for months would list them all otherwise).</summary>
    public const int MaxOpenDaysListed = 62;

    private static readonly StockRequestStatus[] NotOrdered = { StockRequestStatus.Draft, StockRequestStatus.Cancelled, StockRequestStatus.Rejected };

    /// <summary>The branch's stock location, or null when it has none yet (no stock ever moved there).</summary>
    public static Task<int?> BranchLocationIdAsync(IApplicationDbContext context, int branchId, CancellationToken ct) =>
        context.StockLocations.AsNoTracking().Where(l => l.BranchId == branchId).Select(l => (int?)l.Id).FirstOrDefaultAsync(ct);

    /// <summary>
    /// The auto-fed columns of every item with something on day <paramref name="day"/> at the branch:
    ///   Opening    = Σ movements before the day + that day's OpeningBalance movements (they set the starting point);
    ///   Received   = that day's RequestReceipt + TransferIn movements (TransferIn also returned on its own);
    ///   Ordered    = requested quantity of the branch orders SUBMITTED that business day (not Draft / Cancelled / Rejected).
    /// Items absent from the map have all zeros.
    /// </summary>
    public static async Task<Dictionary<int, BranchDayFeed>> FeedAsync(IApplicationDbContext context, int branchId, DateOnly day,
        int cutoffHour, CancellationToken ct)
    {
        var result = new Dictionary<int, (decimal Opening, decimal Ordered, decimal Received, decimal TransferIn)>();
        var locationId = await BranchLocationIdAsync(context, branchId, ct);
        if (locationId is int loc)
        {
            var opening = await context.StockMovements.AsNoTracking()
                .Where(m => m.LocationId == loc && (m.BusinessDate < day || (m.BusinessDate == day && m.Type == StockMovementType.OpeningBalance)))
                .GroupBy(m => m.ItemId).Select(g => new { ItemId = g.Key, Qty = g.Sum(m => m.Quantity) }).ToListAsync(ct);
            foreach (var o in opening)
                result[o.ItemId] = (o.Qty, 0, 0, 0);

            var received = await context.StockMovements.AsNoTracking()
                .Where(m => m.LocationId == loc && m.BusinessDate == day
                    && (m.Type == StockMovementType.RequestReceipt || m.Type == StockMovementType.TransferIn))
                .GroupBy(m => new { m.ItemId, m.Type }).Select(g => new { g.Key.ItemId, g.Key.Type, Qty = g.Sum(m => m.Quantity) }).ToListAsync(ct);
            foreach (var r in received)
            {
                var cur = result.GetValueOrDefault(r.ItemId);
                result[r.ItemId] = (cur.Opening, cur.Ordered, cur.Received + r.Qty, cur.TransferIn + (r.Type == StockMovementType.TransferIn ? r.Qty : 0));
            }
        }

        foreach (var (itemId, qty) in await OrderedAsync(context, branchId, day, cutoffHour, ct))
        {
            var cur = result.GetValueOrDefault(itemId);
            result[itemId] = (cur.Opening, cur.Ordered + qty, cur.Received, cur.TransferIn);
        }

        return result.Where(kv => kv.Value != default).ToDictionary(kv => kv.Key, kv => new BranchDayFeed(kv.Value.Opening, kv.Value.Ordered, kv.Value.Received, kv.Value.TransferIn));
    }

    /// <summary>Requested quantity per item of the branch orders submitted on business day <paramref name="day"/>.</summary>
    public static async Task<Dictionary<int, decimal>> OrderedAsync(IApplicationDbContext context, int branchId, DateOnly day, int cutoffHour, CancellationToken ct)
    {
        var (from, to) = SalesBusinessDay.WideUtcWindow(day);
        var rows = await context.StockRequestLines.AsNoTracking()
            .Where(l => l.StockRequest.BranchId == branchId && !NotOrdered.Contains(l.StockRequest.Status)
                && l.StockRequest.SubmittedAt >= from && l.StockRequest.SubmittedAt < to)
            .Select(l => new { l.ItemId, l.Requested, SubmittedAt = l.StockRequest.SubmittedAt!.Value }).ToListAsync(ct);
        return rows.Where(r => SalesBusinessDay.OfUtc(r.SubmittedAt, cutoffHour) == day)
            .GroupBy(r => r.ItemId).ToDictionary(g => g.Key, g => g.Sum(r => r.Requested));
    }

    /// <summary>The first day of the branch's inventory: its earliest «جرد اليوم» row or its first OpeningBalance — null =
    /// not started yet.</summary>
    public static async Task<DateOnly?> BranchStartAsync(IApplicationDbContext context, int branchId, CancellationToken ct)
    {
        var firstDay = await context.BranchInventoryDays.AsNoTracking().Where(d => d.BranchId == branchId)
            .MinAsync(d => (DateOnly?)d.BusinessDate, ct);
        var firstOpening = await context.StockMovements.AsNoTracking()
            .Where(m => m.Location.BranchId == branchId && m.Type == StockMovementType.OpeningBalance)
            .MinAsync(m => (DateOnly?)m.BusinessDate, ct);
        if (firstDay is null) return firstOpening;
        if (firstOpening is null) return firstDay;
        return firstDay < firstOpening ? firstDay : firstOpening;
    }

    public static Task<DateOnly?> LatestClosedAsync(IApplicationDbContext context, int branchId, CancellationToken ct) =>
        context.BranchInventoryDays.AsNoTracking().Where(d => d.BranchId == branchId && d.Status == BranchInventoryDayStatus.Closed)
            .MaxAsync(d => (DateOnly?)d.BusinessDate, ct);

    public static Task<bool> AnyClosedAsync(IApplicationDbContext context, int branchId, CancellationToken ct) =>
        context.BranchInventoryDays.AnyAsync(d => d.BranchId == branchId && d.Status == BranchInventoryDayStatus.Closed, ct);

    /// <summary>The days from the branch's start up to (not including) <paramref name="before"/> that are not Closed —
    /// a day nobody opened counts as open. Oldest first; at most <see cref="MaxOpenDaysListed"/> (the most recent ones).</summary>
    public static async Task<List<DateOnly>> OpenDaysBeforeAsync(IApplicationDbContext context, int branchId, DateOnly before, CancellationToken ct)
    {
        var start = await BranchStartAsync(context, branchId, ct);
        if (start is not DateOnly s || s >= before)
            return new List<DateOnly>();
        var from = before.AddDays(-MaxOpenDaysListed) > s ? before.AddDays(-MaxOpenDaysListed) : s;
        var closed = (await context.BranchInventoryDays.AsNoTracking()
            .Where(d => d.BranchId == branchId && d.Status == BranchInventoryDayStatus.Closed && d.BusinessDate >= from && d.BusinessDate < before)
            .Select(d => d.BusinessDate).ToListAsync(ct)).ToHashSet();
        var open = new List<DateOnly>();
        for (var d = from; d < before; d = d.AddDays(1))
            if (!closed.Contains(d))
                open.Add(d);
        return open;
    }

    /// <summary>The earliest day since the branch start that is not Closed, looking up to <paramref name="upTo"/> (null =
    /// every day up to it is closed, or the branch has not started).</summary>
    public static async Task<DateOnly?> FirstOpenDayAsync(IApplicationDbContext context, int branchId, DateOnly upTo, CancellationToken ct)
    {
        var start = await BranchStartAsync(context, branchId, ct);
        if (start is not DateOnly s || s > upTo)
            return null;
        var closed = (await context.BranchInventoryDays.AsNoTracking()
            .Where(d => d.BranchId == branchId && d.Status == BranchInventoryDayStatus.Closed && d.BusinessDate >= s && d.BusinessDate <= upTo)
            .Select(d => d.BusinessDate).ToListAsync(ct)).ToHashSet();
        for (var d = s; d <= upTo; d = d.AddDays(1))
            if (!closed.Contains(d))
                return d;
        return null;
    }

    /// <summary>The branch's minimum per active item: its override (BranchItemMinimum.MinQty) else the item's
    /// DefaultBranchMinQty. Items with no minimum (0) are absent.</summary>
    public static async Task<Dictionary<int, decimal>> MinimumsAsync(IApplicationDbContext context, int branchId, CancellationToken ct)
    {
        var overrides = await context.BranchItemMinimums.AsNoTracking().Where(m => m.BranchId == branchId && m.MinQty != null)
            .ToDictionaryAsync(m => m.ItemId, m => m.MinQty!.Value, ct);
        var defaults = await context.InventoryItems.AsNoTracking().Where(i => i.IsActive && i.DefaultBranchMinQty > 0)
            .ToDictionaryAsync(i => i.Id, i => i.DefaultBranchMinQty, ct);
        var result = new Dictionary<int, decimal>(defaults);
        foreach (var (itemId, min) in overrides)
            result[itemId] = min;
        return result.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    /// <summary>Quantity on hand per item at the branch (no location yet = empty).</summary>
    public static async Task<Dictionary<int, decimal>> BranchBalancesAsync(IApplicationDbContext context, int branchId, CancellationToken ct)
    {
        var loc = await BranchLocationIdAsync(context, branchId, ct);
        return loc is int l ? await StockRequestQueries.BalancesAsync(context, l, null, ct) : new Dictionary<int, decimal>();
    }

    /// <summary>Active items below their branch minimum (the «تحت الحد» rule of StockRequestQueries).</summary>
    public static async Task<int> BelowMinCountAsync(IApplicationDbContext context, int branchId, CancellationToken ct)
    {
        var mins = await MinimumsAsync(context, branchId, ct);
        if (mins.Count == 0) return 0;
        var balances = await BranchBalancesAsync(context, branchId, ct);
        return mins.Count(kv => StockRequestQueries.IsBelowMin(balances.GetValueOrDefault(kv.Key), kv.Value));
    }

    /// <summary>The quantity that brings <paramref name="balance"/> up to <paramref name="min"/> (0 when not below).</summary>
    public static decimal SuggestedToMin(decimal balance, decimal min) => StockRequestQueries.IsBelowMin(balance, min) ? min - balance : 0m;
}
