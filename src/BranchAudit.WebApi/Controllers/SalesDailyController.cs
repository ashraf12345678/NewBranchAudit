using System.Globalization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-21: «المبيعات اليومية» (docs/design/sales/sales-daily.png) — one day + one branch (ViewSales).
/// A branch manager sees only its branch(es); others pick. ?branch= outside the caller's scope → 403.
/// Index = full page; Results = the same page body, swapped in by wwwroot/js/sales-filters.js without a reload (the
/// Tickets pattern: query-string model SalesFilter, one query service, AbortController, replaceState, session banner);
/// Export = CSV. Every number = ISalesMetricsService.DailyAsync.
/// 2026-10-24 (shift grain): shows the day's three shift cards (cashier, status, gross). A holder of ApproveSalesDay
/// (branch manager) approves the day — SalesRules.CanApproveDay: ≥ 1 shift and every opened shift closed — or returns a
/// closed shift to its cashier with a note (current business day only, so the cashier can still edit it).
/// </summary>
[Authorize(Policy = Policies.ViewSales)]
public class SalesDailyController : Controller
{
    private readonly ISalesMetricsService _metrics;
    private readonly IBranchAccessService _branchAccess;
    private readonly IMoneySettingsService _money;
    private readonly IAuthorizationService _authorization;
    private readonly IApplicationDbContext _context;
    private readonly ISalesLookupService _lookup;

    public SalesDailyController(ISalesMetricsService metrics, IBranchAccessService branchAccess, IMoneySettingsService money,
        IAuthorizationService authorization, IApplicationDbContext context, ISalesLookupService lookup)
    {
        _context = context;
        _lookup = lookup;
        _metrics = metrics;
        _branchAccess = branchAccess;
        _money = money;
        _authorization = authorization;
    }

    [HttpGet]
    public async Task<IActionResult> Index(SalesFilter filter, CancellationToken ct)
    {
        var vm = await BuildAsync(filter, ct);
        return vm is null ? Forbid() : View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Results(SalesFilter filter, CancellationToken ct)
    {
        var vm = await BuildAsync(filter, ct);
        return vm is null ? Forbid() : PartialView("_Body", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Export(SalesFilter filter, CancellationToken ct)
    {
        var vm = await BuildAsync(filter, ct);
        if (vm is null)
            return Forbid();
        if (vm.Data is null)
            return NotFound();
        var name = UiText.T("مبيعات {0} {1}.csv", vm.Data.Branch.Name, vm.Data.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return File(SalesCsv.Daily(vm.Data), "text/csv; charset=utf-8", string.Concat(name.Split(Path.GetInvalidFileNameChars())));
    }

    /// <summary>Null = a requested branch outside the caller's scope (→ 403).</summary>
    private async Task<SalesDailyViewModel?> BuildAsync(SalesFilter filter, CancellationToken ct)
    {
        filter.Normalize(summary: false);
        // the default day = the sales business day (before the night cutoff = yesterday)
        filter.Date ??= _lookup.BusinessDay().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (filter.Branch is int requested && !await _branchAccess.CanAccessBranchAsync(requested))
            return null;

        var branches = await _metrics.BranchesAsync(ct);
        var vm = new SalesDailyViewModel { Filter = filter, Branches = branches, Money = await _money.GetAsync(ct) };
        var branchId = filter.Branch ?? branches.FirstOrDefault()?.Id;
        if (branchId is null)
            return vm;
        filter.Branch = branchId;

        // a cashier of another branch (left in the URL after a branch change) is dropped, not an error
        var data = await _metrics.DailyAsync(branchId.Value, filter, ct);
        if (filter.Cashier is { } c && data.CashierOptions.All(o => o.Id != c))
        {
            filter.Cashier = null;
            data = await _metrics.DailyAsync(branchId.Value, filter, ct);
        }

        vm.Data = data;
        vm.IsBusinessDay = data.Day == _lookup.BusinessDay();
        vm.CanEnter = vm.IsBusinessDay && await HoldsAsync(Policies.EnterSales);
        vm.CanUnlock = vm.IsBusinessDay && data.Entry?.Status == SalesEntryStatus.Approved && await HoldsAsync(Policies.UnlockSalesDay);
        vm.CanApprove = data.Entry?.Status == SalesEntryStatus.Draft && await HoldsAsync(Policies.ApproveSalesDay);
        return vm;
    }

    // ===================================================================== branch manager: approve the day / return a shift

    [Authorize(Policy = Policies.ApproveSalesDay)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveDay(int id, string? notes, string? returnUrl, CancellationToken ct)
    {
        var day = await _context.DailySalesEntries.Include(e => e.Shifts).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (day is null)
            return NotFound();
        if (!await _branchAccess.CanAccessBranchAsync(day.BranchId) || day.BusinessDate > _lookup.BusinessDay())
            return Forbid();
        if (day.Status == SalesEntryStatus.Approved)
            TempData["ToastError"] = UiText.T("اليوم ده معتمد بالفعل.");
        else if (!BranchAudit.Application.Sales.SalesRules.CanApproveDay(day.Shifts.Select(s => s.Status).ToList()))
            TempData["ToastError"] = UiText.T("مينفعش تعتمد اليوم وفيه شيفت لسه مفتوح (أو مفيش ولا شيفت متسجل).");
        else
        {
            day.Status = SalesEntryStatus.Approved;
            day.ApprovedAt = DateTime.UtcNow;
            day.ApprovedBy = UserId;
            day.Notes = string.IsNullOrWhiteSpace(notes) ? day.Notes : notes.Trim()[..Math.Min(1000, notes.Trim().Length)];
            day.UpdatedAt = day.ApprovedAt;
            day.UpdatedBy = UserId;
            await _context.SaveChangesAsync(CancellationToken.None);
            TempData["ToastSuccess"] = UiText.T("تم اعتماد اليوم — دخل في «ملخص المبيعات».");
        }
        return Back(returnUrl, day);
    }

    [Authorize(Policy = Policies.ApproveSalesDay)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReturnShift(int id, string? note, string? returnUrl, CancellationToken ct)
    {
        var shift = await _context.SalesShiftEntries.Include(s => s.Day).FirstOrDefaultAsync(s => s.Id == id, ct);
        if (shift is null)
            return NotFound();
        // الإرجاع لليوم التجاري الحالي بس (الكاشير مش بيقدر يعدّل يوم فات)، ولليوم اللي لسه ما اتعتمدش
        if (!await _branchAccess.CanAccessBranchAsync(shift.Day.BranchId) || shift.Day.BusinessDate != _lookup.BusinessDay()
            || shift.Day.Status == SalesEntryStatus.Approved)
            return Forbid();
        note = note?.Trim();
        if (string.IsNullOrEmpty(note))
            TempData["ToastError"] = UiText.T("اكتب للكاشير سبب الإرجاع.");
        else if (shift.Status != SalesShiftStatus.Closed)
            TempData["ToastError"] = UiText.T("الشيفت ده لسه مفتوح.");
        else
        {
            shift.Status = SalesShiftStatus.Open;
            shift.ReturnNote = note[..Math.Min(500, note.Length)];
            shift.ReturnedAt = DateTime.UtcNow;
            shift.ReturnedBy = UserId;
            shift.UpdatedAt = shift.ReturnedAt;
            shift.UpdatedBy = UserId;
            await _context.SaveChangesAsync(CancellationToken.None);
            TempData["ToastSuccess"] = UiText.T("تم إرجاع الشيفت {0} للكاشير.", SalesText.Shift(shift.Shift));
        }
        return Back(returnUrl, shift.Day);
    }

    private IActionResult Back(string? returnUrl, BranchAudit.Domain.Entities.DailySalesEntry day) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index), new { branch = day.BranchId, date = day.BusinessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });

    private string? UserId => User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    private async Task<bool> HoldsAsync(string policy) => (await _authorization.AuthorizeAsync(User, policy)).Succeeded;
}
