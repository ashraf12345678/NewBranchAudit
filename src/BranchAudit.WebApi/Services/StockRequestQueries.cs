using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-11-22: Inventory — the shared reads of branch orders and warehouse stock: scope filters (one per permission,
/// through IOrgScopeService — never a role), the warehouse balance map, the «تحت الحد» rule and the inbox numbers.
/// StockInbox, StockRequests, Warehouse and the sidebar badges all read these.
/// </summary>
public static class StockRequestQueries
{
    /// <summary>The orders a scope covers: All → every order; else orders of the scope's branches (or created by the
    /// people an Own / Department scope covers).</summary>
    public static IQueryable<StockRequest> InScope(IQueryable<StockRequest> requests, ScopeSpec spec)
    {
        if (spec.IsAll)
            return requests;
        var branchIds = spec.BranchIds;
        var userIds = spec.UserIds;
        return requests.Where(r => branchIds.Contains(r.BranchId) || (r.CreatedBy != null && userIds.Contains(r.CreatedBy)));
    }

    /// <summary>The union of what the user may see on «طلبات البضاعة»: CreateStockRequests ∪ ConfirmStockReceipt ∪
    /// ViewAllStockRequests ∪ FulfillStockRequests (the warehouse sees every order). Null = nothing.</summary>
    public static async Task<ScopeSpec?> ListScopeAsync(ClaimsPrincipal user, IAuthorizationService authorization, IOrgScopeService scope)
    {
        if ((await authorization.AuthorizeAsync(user, Policies.FulfillStockRequests)).Succeeded)
            return ScopeSpec.All;

        ScopeSpec? result = null;
        foreach (var key in new[] { Policies.ViewAllStockRequests, Policies.CreateStockRequests, Policies.ConfirmStockReceipt })
        {
            if (!(await authorization.AuthorizeAsync(user, key)).Succeeded)
                continue;
            var spec = await scope.ScopeAsync(user, key);
            if (spec.IsAll)
                return ScopeSpec.All;
            result ??= new ScopeSpec();
            result.BranchIds.UnionWith(spec.BranchIds);
            result.UserIds.UnionWith(spec.UserIds);
        }
        return result;
    }

    /// <summary>Quantity on hand per item at a location (items without a balance row = 0, absent from the map).</summary>
    public static async Task<Dictionary<int, decimal>> BalancesAsync(IApplicationDbContext context, int locationId, IEnumerable<int>? itemIds, CancellationToken ct)
    {
        var q = context.StockBalances.AsNoTracking().Where(b => b.LocationId == locationId);
        if (itemIds is not null)
        {
            var ids = itemIds.Distinct().ToList();
            q = q.Where(b => ids.Contains(b.ItemId));
        }
        return await q.ToDictionaryAsync(b => b.ItemId, b => b.Quantity, ct);
    }

    /// <summary>«تحت الحد»: a minimum is set and the quantity is below it.</summary>
    public static bool IsBelowMin(decimal quantity, decimal min) => min > 0 && quantity < min;

    /// <summary>Active items whose main-warehouse quantity is below their minimum.</summary>
    public static async Task<int> WarehouseBelowMinCountAsync(IApplicationDbContext context, int warehouseId, CancellationToken ct) =>
        await context.InventoryItems.AsNoTracking()
            .Where(i => i.IsActive && i.MinWarehouseQty > 0)
            .CountAsync(i => (context.StockBalances.Where(b => b.LocationId == warehouseId && b.ItemId == i.Id).Select(b => (decimal?)b.Quantity).FirstOrDefault() ?? 0m)
                < i.MinWarehouseQty, ct);

    /// <summary>The four KPI cards of «طلبات الفروع».</summary>
    public static async Task<InboxKpis> InboxKpisAsync(IApplicationDbContext context, int warehouseId, CancellationToken ct)
    {
        var todayStartUtc = BranchAudit.Domain.Common.AppClock.StartOfDayUtc(BranchAudit.Domain.Common.AppClock.Today);
        var submitted = context.StockRequests.Where(r => r.Status == StockRequestStatus.Submitted);
        var approved = context.StockRequests.Where(r => r.Status == StockRequestStatus.Approved);
        var shippedToday = context.StockRequests.Where(r => r.ShippedAt >= todayStartUtc
            && (r.Status == StockRequestStatus.Shipped || r.Status == StockRequestStatus.Received || r.Status == StockRequestStatus.ReceivedWithDifferences));
        return new InboxKpis(
            await submitted.CountAsync(ct),
            await submitted.CountAsync(r => r.Priority == StockRequestPriority.Urgent, ct),
            await approved.CountAsync(ct),
            await approved.MinAsync(r => r.ApprovedAt, ct),
            await shippedToday.CountAsync(ct),
            await shippedToday.Select(r => r.BranchId).Distinct().CountAsync(ct),
            await WarehouseBelowMinCountAsync(context, warehouseId, ct));
    }
}

public sealed record InboxKpis(int New, int NewUrgent, int Preparing, DateTime? OldestPreparingSince, int ShippedToday,
    int ShippedTodayBranches, int BelowMin);
