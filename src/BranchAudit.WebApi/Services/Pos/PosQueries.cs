using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Pos;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services.Pos;

public interface IPosQueries
{
    /// <summary>One order for the receipt / details. Null = not found or not allowed (the cashier of the order's shift, or
    /// ViewPosOrders on the branch).</summary>
    Task<PosOrderView?> OrderAsync(ClaimsPrincipal user, int orderId, CancellationToken ct);

    Task<PosOrdersViewModel?> ListAsync(ClaimsPrincipal user, int? branchId, DateOnly? date, int? shiftId, string? status, string? q, CancellationToken ct);

    /// <summary>The cashier's held orders on his shift (bottom bar «المعلّقة»).</summary>
    Task<List<PosOrderView>> HeldAsync(int salesShiftEntryId, CancellationToken ct);
}

/// <summary>
/// 2026-12-01: POS — every READ of orders for the screens (receipt, «طلبات الشيفت», details). A cashier (UsePos without
/// ViewPosOrders) sees only the orders of HIS current shift; ViewPosOrders sees every shift / day of the branches in its
/// scope. Names come from Identity; shift labels from IPosShiftGateway; nothing here writes.
/// </summary>
public class PosQueries : IPosQueries
{
    private const int MaxListed = 500;

    private readonly IApplicationDbContext _context;
    private readonly IPosAccess _access;
    private readonly IPosShiftGateway _shifts;
    private readonly IPosBranchSwitch _branches;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IMoneySettingsService _money;

    public PosQueries(IApplicationDbContext context, IPosAccess access, IPosShiftGateway shifts, IPosBranchSwitch branches,
        UserManager<ApplicationUser> users, IMoneySettingsService money)
    {
        _context = context;
        _access = access;
        _shifts = shifts;
        _branches = branches;
        _users = users;
        _money = money;
    }

    private static string UserIdOf(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    private async Task<Dictionary<string, string>> NamesAsync(IEnumerable<string?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => !string.IsNullOrEmpty(i)).Distinct().ToList();
        if (list.Count == 0) return new();
        return await _users.Users.AsNoTracking().Where(u => list.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email ?? "" : u.FullName, ct);
    }

    public async Task<PosOrderView?> OrderAsync(ClaimsPrincipal user, int orderId, CancellationToken ct)
    {
        var o = await _context.PosOrders.AsNoTracking().Include(x => x.Lines).Include(x => x.Payments)
            .AsSplitQuery().FirstOrDefaultAsync(x => x.Id == orderId, ct);
        if (o is null)
            return null;
        var mine = o.CashierUserId == UserIdOf(user) && await _access.CoversAsync(user, Policies.UsePos, o.BranchId);
        if (!mine && !await _access.CoversAsync(user, Policies.ViewPosOrders, o.BranchId))
            return null;

        var shift = await _shifts.GetAsync(o.SalesShiftEntryId, ct);
        var names = await NamesAsync(new[] { o.CashierUserId, o.VoidedBy }, ct);
        var branch = await _branches.BranchAsync(o.BranchId, ct);
        var refundedQty = await _context.PosOrderLines.AsNoTracking()
            .Where(l => l.Order.RefundOfOrderId == o.Id && l.Order.Status == PosOrderStatus.Paid && l.RefundOfLineId != null)
            .GroupBy(l => l.RefundOfLineId!.Value).Select(g => new { g.Key, Qty = -g.Sum(l => l.Quantity) }).ToDictionaryAsync(g => g.Key, g => g.Qty, ct);
        var refunds = await _context.PosOrders.AsNoTracking().Where(r => r.RefundOfOrderId == o.Id && r.Status == PosOrderStatus.Paid)
            .OrderBy(r => r.Id).Select(r => new { r.Id, r.Number, r.CreatedAt, r.Total, r.Reason }).ToListAsync(ct);
        int? refundOfNumber = o.RefundOfOrderId is int rid
            ? await _context.PosOrders.AsNoTracking().Where(r => r.Id == rid).Select(r => (int?)r.Number).FirstOrDefaultAsync(ct)
            : null;

        var view = Base(o, shift, names);
        view.BranchName = branch is { } b ? UiLanguage.Pick(b.Name, b.NameEn) : "#" + o.BranchId;
        view.BranchCity = branch?.City;
        view.RefundOfNumber = refundOfNumber;
        view.Note = o.Note;
        view.Reason = o.Reason;
        view.VoidReason = o.VoidReason;
        view.VoidedBy = o.VoidedBy is string vb ? names.GetValueOrDefault(vb) : null;
        view.VoidedAt = o.VoidedAt is DateTime va ? PosText.DateTimeText(va) : null;
        view.Lines = o.Lines.OrderBy(l => l.SortOrder).ThenBy(l => l.Id).Select(l => new PosOrderLineView(l.Id,
            PosText.ProductName(l.ProductName, l.ProductNameEn), PosText.ProductName(l.SizeName, l.SizeNameEn), l.Quantity, l.UnitPrice, l.LineTotal, l.Note,
            o.RefundOfOrderId is null && o.Status == PosOrderStatus.Paid ? l.Quantity - refundedQty.GetValueOrDefault(l.Id) : 0)).ToList();
        view.Payments = o.Payments.OrderBy(p => p.Id).Select(p => new PosPaymentView(PosText.Payment(p.Method), p.Amount, p.Tendered, p.Change)).ToList();
        view.Refunds = refunds.Select(r => new PosOrderBrief(r.Id, r.Number, PosText.DateTimeText(r.CreatedAt), r.Total, r.Reason ?? "")).ToList();
        return view;
    }

    private static PosOrderView Base(PosOrder o, PosShiftInfo? shift, Dictionary<string, string> names) => new()
    {
        Id = o.Id, BranchId = o.BranchId, Number = o.Number, BusinessDate = o.BusinessDate,
        When = PosText.DateTimeText(o.PaidAt ?? o.CreatedAt), Time = PosText.Time(o.PaidAt ?? o.CreatedAt),
        CashierName = names.GetValueOrDefault(o.CashierUserId) ?? "", ShiftName = shift is null ? "" : SalesText.Shift(shift.Shift),
        ShiftId = o.SalesShiftEntryId, Status = o.Status, IsRefund = o.RefundOfOrderId is not null, RefundOfOrderId = o.RefundOfOrderId,
        Channel = PosText.Channel(o.Channel, o.SalesAppName), IsAppOrder = o.Channel == SalesChannel.DeliveryApps, Subtotal = o.Subtotal, Vat = o.Vat, VatRatePercent = o.VatRatePercent, Total = o.Total,
        ReprintCount = o.ReprintCount, Consumed = o.ConsumedInDayId is not null
    };

    public async Task<PosOrdersViewModel?> ListAsync(ClaimsPrincipal user, int? branchId, DateOnly? date, int? shiftId, string? status, string? q,
        CancellationToken ct)
    {
        var userId = UserIdOf(user);
        var manager = await _access.HoldsAsync(user, Policies.ViewPosOrders);
        var vm = new PosOrdersViewModel { Status = status, Q = q?.Trim(), Money = await _money.GetAsync(ct) };
        IQueryable<PosOrder> query = _context.PosOrders.AsNoTracking();

        if (manager)
        {
            vm.Branches = (await _access.BranchesAsync(user, Policies.ViewPosOrders, ct));
            var allowed = vm.Branches.Select(b => b.Id).ToHashSet();
            if (branchId is int requested && !allowed.Contains(requested))
                return null; // 403
            vm.BranchId = branchId ?? vm.Branches.FirstOrDefault()?.Id;
            if (vm.BranchId is not int b)
                return vm;
            vm.Date = date ?? _shifts.BusinessDay();
            var shifts = await _shifts.PosShiftsOfDayAsync(b, vm.Date, ct);
            var cashierNames = await NamesAsync(shifts.Select(s => s.CashierUserId), ct);
            vm.Shifts = shifts.Select(s => new OptionItem(s.ShiftEntryId, SalesText.Shift(s.Shift) + " · " + cashierNames.GetValueOrDefault(s.CashierUserId))).ToList();
            vm.ShiftId = shiftId is int sid && shifts.Any(s => s.ShiftEntryId == sid) ? sid : null;
            query = query.Where(o => o.BranchId == b && o.BusinessDate == vm.Date);
            if (vm.ShiftId is int only)
                query = query.Where(o => o.SalesShiftEntryId == only);
            vm.CanVoid = await _access.CoversAsync(user, Policies.VoidPosOrders, b);
            vm.CanRefund = await _access.CoversAsync(user, Policies.RefundPosOrders, b);
        }
        else
        {
            // the cashier: his own current shift on the branch (UsePos) — nothing else
            var sell = await _access.SellBranchesAsync(user, ct);
            var b = branchId is int r && sell.Any(x => x.Id == r) ? r : sell.FirstOrDefault()?.Id;
            if (branchId is not null && b != branchId)
                return null;
            vm.CashierMode = true;
            vm.BranchId = b;
            vm.Branches = sell;
            vm.Date = _shifts.BusinessDay();
            var shift = b is int bb ? await _shifts.OpenShiftOfAsync(userId, bb, ct) : null;
            if (shift is null)
                return vm;
            vm.ShiftId = shift.ShiftEntryId;
            query = query.Where(o => o.SalesShiftEntryId == shift.ShiftEntryId);
        }

        query = status switch
        {
            "paid" => query.Where(o => o.Status == PosOrderStatus.Paid && o.RefundOfOrderId == null),
            "refund" => query.Where(o => o.RefundOfOrderId != null),
            "held" => query.Where(o => o.Status == PosOrderStatus.Open),
            "voided" => query.Where(o => o.Status == PosOrderStatus.Voided || o.Status == PosOrderStatus.Cancelled),
            _ => query
        };
        if (int.TryParse(vm.Q, out var number))
            query = query.Where(o => o.Number == number);

        var orders = await query.OrderByDescending(o => o.Number).Take(MaxListed).ToListAsync(ct);
        var shiftInfos = await _shifts.ShiftsAsync(orders.Select(o => o.SalesShiftEntryId).Distinct().ToList(), ct);
        var names = await NamesAsync(orders.Select(o => o.CashierUserId), ct);
        vm.Orders = orders.Select(o => Base(o, shiftInfos.GetValueOrDefault(o.SalesShiftEntryId), names)).ToList();
        vm.PaidTotal = orders.Where(o => o.Status == PosOrderStatus.Paid).Sum(o => o.Total);
        vm.PaidCount = orders.Count(o => o.Status == PosOrderStatus.Paid && o.RefundOfOrderId == null);
        return vm;
    }

    public async Task<List<PosOrderView>> HeldAsync(int salesShiftEntryId, CancellationToken ct)
    {
        var orders = await _context.PosOrders.AsNoTracking().Where(o => o.SalesShiftEntryId == salesShiftEntryId && o.Status == PosOrderStatus.Open)
            .OrderBy(o => o.Number).ToListAsync(ct);
        return orders.Select(o => Base(o, null, new())).ToList();
    }
}
