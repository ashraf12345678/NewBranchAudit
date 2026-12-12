using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services.Pos;

/// <summary>The derived numbers of one POS shift (the shift-close screen + the lines handed to the Sales module).</summary>
public sealed record PosShiftSummary(
    PosShiftLines Lines,
    decimal ExpectedCash,
    int OpenOrders,
    int VoidedOrders,
    int RefundOrders,
    decimal AverageOrder,
    IReadOnlyList<(int SalesAppId, string Name)> AppNames);

public interface IPosShiftTotals
{
    Task<PosShiftSummary> ForShiftAsync(int salesShiftEntryId, CancellationToken ct);
}

/// <summary>
/// 2026-12-01: POS — THE derivation of a shift's Sales lines from its POS orders (one place). Only PAID orders count
/// (sale orders positive, refund orders negative); a voided order is out of every amount and counted in VoidCount /
/// VoidAmount; held (Open) and cancelled orders are out.
///   Gross = Σ Total · Tax = Σ Vat · Orders = number of paid SALE orders (refund orders reduce the amounts, not the count)
///   Channels = Σ Total per channel (DeliveryApps = Σ of the app orders) · Apps = Σ Total per app
///   Payments = Σ payment Amount per method (app orders = ViaApp) · ExpectedCash = Σ Cash amounts (incl. cash refunds, −)
/// Zero rows are left out (like a typed shift). The Sales module then applies its own commission snapshot and checks, so
/// every Sales number is identical whether the lines came from the POS or were typed.
/// </summary>
public class PosShiftTotals : IPosShiftTotals
{
    private readonly IApplicationDbContext _context;

    public PosShiftTotals(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<PosShiftSummary> ForShiftAsync(int salesShiftEntryId, CancellationToken ct)
    {
        var orders = await _context.PosOrders.AsNoTracking().Include(o => o.Payments)
            .Where(o => o.SalesShiftEntryId == salesShiftEntryId)
            .Select(o => new
            {
                o.Status, o.Total, o.Vat, o.Channel, o.SalesAppId, o.SalesAppName, IsRefund = o.RefundOfOrderId != null,
                Payments = o.Payments.Select(p => new { p.Method, p.Amount }).ToList()
            }).ToListAsync(ct);
        var paid = orders.Where(o => o.Status == PosOrderStatus.Paid).ToList();
        var voided = orders.Where(o => o.Status == PosOrderStatus.Voided).ToList();

        var gross = paid.Sum(o => o.Total);
        var tax = paid.Sum(o => o.Vat);
        var count = paid.Count(o => !o.IsRefund);

        var channels = new List<(SalesChannel, decimal, int)>();
        foreach (var c in new[] { SalesChannel.DineIn, SalesChannel.Takeaway, SalesChannel.DirectDelivery, SalesChannel.DeliveryApps })
        {
            var rows = paid.Where(o => o.Channel == c).ToList();
            var amount = rows.Sum(o => o.Total);
            var n = rows.Count(o => !o.IsRefund);
            if (amount != 0 || n != 0)
                channels.Add((c, amount, n));
        }

        var apps = paid.Where(o => o.Channel == SalesChannel.DeliveryApps && o.SalesAppId is not null)
            .GroupBy(o => o.SalesAppId!.Value)
            .Select(g => (SalesAppId: g.Key, Amount: g.Sum(o => o.Total), Orders: g.Count(o => !o.IsRefund), Name: g.Select(o => o.SalesAppName).FirstOrDefault() ?? "#" + g.Key))
            .Where(a => a.Amount != 0 || a.Orders != 0)
            .OrderBy(a => a.SalesAppId).ToList();

        var payments = new List<(SalesPaymentMethod, decimal, int)>();
        foreach (var m in SalesText.PaymentMethods)
        {
            var amount = paid.Sum(o => o.Payments.Where(p => p.Method == m).Sum(p => p.Amount));
            var n = paid.Count(o => !o.IsRefund && o.Payments.Any(p => p.Method == m));
            if (amount != 0 || n != 0)
                payments.Add((m, amount, n));
        }
        var expectedCash = paid.Sum(o => o.Payments.Where(p => p.Method == SalesPaymentMethod.Cash).Sum(p => p.Amount));

        var lines = new PosShiftLines(gross, tax, count, voided.Count, voided.Sum(o => o.Total), channels,
            apps.Select(a => (a.SalesAppId, a.Amount, a.Orders)).ToList(), payments);
        return new PosShiftSummary(lines, expectedCash, orders.Count(o => o.Status == PosOrderStatus.Open), voided.Count,
            paid.Count(o => o.IsRefund), SalesCommission.AverageOrder(gross, count), apps.Select(a => (a.SalesAppId, a.Name)).ToList());
    }
}

/// <summary>
/// 2026-12-01: POS → inventory (IPosConsumptionSource) — the ONLY way another module reads sold quantities. See the
/// interface for the claim rule (an order is consumed by exactly one inventory day close; a reopen releases it).
/// </summary>
public class PosConsumptionSource : IPosConsumptionSource
{
    private readonly IApplicationDbContext _context;

    public PosConsumptionSource(IApplicationDbContext context)
    {
        _context = context;
    }

    public Task<List<PosSoldLine>> UnclaimedAsync(int branchId, DateOnly? fromDate, DateOnly toDate, CancellationToken ct) =>
        _context.PosOrderLines.AsNoTracking()
            .Where(l => l.Order.BranchId == branchId && l.Order.Status == PosOrderStatus.Paid && l.Order.ConsumedInDayId == null
                && l.Order.BusinessDate <= toDate && (fromDate == null || l.Order.BusinessDate >= fromDate))
            .Select(l => new PosSoldLine(l.OrderId, l.Order.Number, l.ProductId, l.ProductSizeId, l.ProductName, l.SizeName, l.SizeFactor,
                l.Quantity, l.RecipeVersionId, l.Order.BusinessDate))
            .ToListAsync(ct);

    public Task<List<PosSoldLine>> ClaimedByAsync(int inventoryDayId, CancellationToken ct) =>
        _context.PosOrderLines.AsNoTracking()
            .Where(l => l.Order.ConsumedInDayId == inventoryDayId && l.Order.Status == PosOrderStatus.Paid)
            .Select(l => new PosSoldLine(l.OrderId, l.Order.Number, l.ProductId, l.ProductSizeId, l.ProductName, l.SizeName, l.SizeFactor,
                l.Quantity, l.RecipeVersionId, l.Order.BusinessDate))
            .ToListAsync(ct);

    public async Task<int> ClaimAsync(int branchId, DateOnly upTo, int inventoryDayId, CancellationToken ct)
    {
        var orders = await _context.PosOrders
            .Where(o => o.BranchId == branchId && o.Status == PosOrderStatus.Paid && o.ConsumedInDayId == null && o.BusinessDate <= upTo)
            .ToListAsync(ct);
        foreach (var o in orders)
            o.ConsumedInDayId = inventoryDayId;
        return orders.Count;
    }

    public async Task<int> ReleaseAsync(int inventoryDayId, CancellationToken ct)
    {
        var orders = await _context.PosOrders.Where(o => o.ConsumedInDayId == inventoryDayId).ToListAsync(ct);
        foreach (var o in orders)
            o.ConsumedInDayId = null;
        return orders.Count;
    }
}
