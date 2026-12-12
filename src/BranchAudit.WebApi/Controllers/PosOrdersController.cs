using System.Globalization;
using BranchAudit.Application.Pos;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using BranchAudit.WebApi.Services.Pos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-12-01: «طلبات الشيفت» / «طلبات نقطة البيع» (no mockup — the list-page style of Raqib). The cashier (UsePos only)
/// sees HIS current shift's orders (reprint, resume a held one); ViewPosOrders sees every shift / day of the branches in its
/// scope with filters, and Details carries the void (VoidPosOrders) / refund (RefundPosOrders) forms. Rules =
/// PosOrderService; reads = PosQueries.
/// </summary>
[Authorize]
public class PosOrdersController : Controller
{
    private readonly IPosQueries _queries;
    private readonly IPosOrderService _orders;
    private readonly IPosAccess _access;
    private readonly IPosShiftGateway _shifts;
    private readonly IMoneySettingsService _money;

    public PosOrdersController(IPosQueries queries, IPosOrderService orders, IPosAccess access, IPosShiftGateway shifts, IMoneySettingsService money)
    {
        _queries = queries;
        _orders = orders;
        _access = access;
        _shifts = shifts;
        _money = money;
    }

    private async Task<bool> MayListAsync() =>
        await _access.HoldsAsync(User, Policies.ViewPosOrders) || await _access.HoldsAsync(User, Policies.UsePos);

    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, string? date, int? shiftId, string? status, string? q, CancellationToken ct)
    {
        if (!await MayListAsync())
            return Forbid();
        DateOnly? day = DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        var vm = await _queries.ListAsync(User, branchId, day, shiftId, status, q, ct);
        return vm is null ? Forbid() : View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, string? returnUrl, CancellationToken ct) =>
        await DetailsViewAsync(id, returnUrl, new List<string>(), ct) is { } view ? view : NotFound();

    private async Task<IActionResult?> DetailsViewAsync(int id, string? returnUrl, List<string> errors, CancellationToken ct)
    {
        var order = await _queries.OrderAsync(User, id, ct);
        if (order is null)
            return null;
        var vm = new PosOrderDetailsViewModel
        {
            Order = order,
            Money = await _money.GetAsync(ct),
            ErrorMessages = errors,
            CanPrint = order.Status is PosOrderStatus.Paid or PosOrderStatus.Voided,
            BackUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Action(nameof(Index), new { branchId = order.BranchId })
        };
        // void: the same rule the service applies (shown, never trusted)
        if (await _access.CoversAsync(User, Policies.VoidPosOrders, order.BranchId))
        {
            var shift = await _shifts.GetAsync(order.ShiftId, ct);
            var open = shift is not null && shift.IsOpen && shift.BusinessDate == _shifts.BusinessDay();
            vm.CanVoid = PosOrderRules.CanVoid(order.Status, order.IsRefund, open, order.Consumed);
            if (!vm.CanVoid && order.Status == PosOrderStatus.Paid && !order.IsRefund)
                vm.VoidBlockedReason = order.Consumed
                    ? UiText.T("مكوّنات الطلب ده اتخصمت في جرد يوم متقفل — اعمل مرتجع بدل الإلغاء.")
                    : UiText.T("الإلغاء بيكون في نفس الشيفت قبل ما يتقفل بس — بعد كده اعمل مرتجع.");
        }
        if (await _access.CoversAsync(User, Policies.RefundPosOrders, order.BranchId))
        {
            vm.CanRefund = order.Status == PosOrderStatus.Paid && !order.IsRefund && order.Lines.Any(l => l.RefundableQty > 0);
            if (!vm.CanRefund && order.Status == PosOrderStatus.Paid && !order.IsRefund)
                vm.RefundBlockedReason = UiText.T("الطلب ده اترجع بالكامل.");
            vm.IsAppOrder = order.IsAppOrder;
            vm.RefundMethods = await _shifts.PaymentMethodsAsync(ct);
        }
        return View("Details", vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Void(int id, string? reason, string? returnUrl, CancellationToken ct)
    {
        var r = await _orders.VoidAsync(User, id, reason, ct);
        if (r.Status == 403) return Forbid();
        if (r.Status == 404) return NotFound();
        if (!r.Ok)
            return await DetailsViewAsync(id, returnUrl, new List<string> { r.Error! }, ct) ?? NotFound();
        TempData["ToastSuccess"] = UiText.T("تم إلغاء الطلب #{0}.", r.Number!);
        return RedirectToAction(nameof(Details), new { id, returnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Refund(PosRefundInput input, string? returnUrl, CancellationToken ct)
    {
        var r = await _orders.RefundAsync(User, input, ct);
        if (r.Status == 403) return Forbid();
        if (r.Status == 404) return NotFound();
        if (!r.Ok)
            return await DetailsViewAsync(input.OrderId, returnUrl, new List<string> { r.Error! }, ct) ?? NotFound();
        TempData["ToastSuccess"] = UiText.T("تم تسجيل المرتجع #{0} بقيمة {1}.", r.Number!, PosText.Signed(r.Total));
        return RedirectToAction(nameof(Details), new { id = r.OrderId, returnUrl });
    }
}
