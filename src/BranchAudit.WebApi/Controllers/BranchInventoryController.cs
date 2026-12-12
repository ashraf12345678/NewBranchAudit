using System.Globalization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: Inventory phase 2 — «جرد اليوم» (Index: one branch × one business day; SaveEntry = the per-row AJAX draft
/// save; Close; Reopen) and «سجل الجرد» (History). Every rule lives in IBranchInventoryService; this controller only maps
/// results (403 → Forbid, 404 → NotFound, 400/409 → the page again with the errors).
/// </summary>
[Authorize]
public class BranchInventoryController : Controller
{
    private readonly IBranchInventoryService _service;
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _users;

    public BranchInventoryController(IBranchInventoryService service, IApplicationDbContext context, UserManager<ApplicationUser> users)
    {
        _service = service;
        _context = context;
        _users = users;
    }

    public static DateOnly? ParseDate(string? s) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public static DateOnly? ParseMonth(string? s) =>
        DateOnly.TryParseExact(s + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, string? date, CancellationToken ct)
    {
        var branches = await _service.SheetBranchesAsync(User, ct);
        if (branches.Count == 0)
            return Forbid();
        var bid = branchId ?? branches[0].Id;
        if (branches.All(b => b.Id != bid))
            return Forbid();
        var today = _service.BusinessToday();
        var day = ParseDate(date) ?? today;
        if (day > today)
            return RedirectToAction(nameof(Index), new { branchId = bid });

        var vm = await _service.BuildSheetAsync(User, bid, day, ct);
        if (vm is null)
            return Forbid();
        if (TempData["InvErrors"] is string errs)
            vm.ErrorMessages = errs.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        return View(vm);
    }

    /// <summary>Per-row draft save (JSON body + RequestVerificationToken header), like AssessmentResults.SaveGradeItem.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveEntry([FromBody] BranchInventoryEntryInput input, CancellationToken ct)
    {
        if (input is null)
            return BadRequest();
        var (status, result) = await _service.SaveEntryAsync(User, input, ct);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(status, result);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Close(int branchId, string date, bool confirmUncounted, bool confirmNotComputed, CancellationToken ct)
    {
        var day = ParseDate(date);
        if (day is null)
            return BadRequest();
        return Map(await _service.CloseAsync(User, branchId, day.Value, confirmUncounted, confirmNotComputed, ct), branchId, day.Value);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reopen(int branchId, string date, string? reason, CancellationToken ct)
    {
        var day = ParseDate(date);
        if (day is null)
            return BadRequest();
        return Map(await _service.ReopenAsync(User, branchId, day.Value, reason, ct), branchId, day.Value);
    }

    private IActionResult Map(StockResult result, int branchId, DateOnly day)
    {
        if (result.Status == 403) return Forbid();
        if (result.Status == 404) return NotFound();
        if (result.Ok)
            TempData["ToastSuccess"] = result.Message;
        else
            TempData["InvErrors"] = string.Join("\n", result.Errors.Take(60));
        return RedirectToAction(nameof(Index), new { branchId, date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
    }

    /// <summary>«سجل الجرد»: the branch's days of one month (status, counted items, items with a variance, wastage totals).</summary>
    [HttpGet]
    public async Task<IActionResult> History(int? branchId, string? month, CancellationToken ct)
    {
        var branches = await _service.SheetBranchesAsync(User, ct);
        if (branches.Count == 0)
            return Forbid();
        var bid = branchId ?? branches[0].Id;
        if (branches.All(b => b.Id != bid))
            return Forbid();
        var today = _service.BusinessToday();
        var m = ParseMonth(month) ?? InventoryReportService.MonthStart(today);
        var from = InventoryReportService.MonthStart(m);
        var to = from.AddMonths(1);

        var days = await _context.BranchInventoryDays.AsNoTracking()
            .Where(d => d.BranchId == bid && d.BusinessDate >= from && d.BusinessDate < to)
            .Select(d => new
            {
                d.BusinessDate, d.Status, d.ClosedBy, d.ClosedAt, Reopens = d.Reopens.Count,
                Items = d.Entries.Count, Counted = d.Entries.Count(e => e.CountedQty != null),
                WithVariance = d.Entries.Count(e => e.SnapVariance != null && e.SnapVariance != 0),
                Ws = d.Entries.Sum(e => (decimal?)e.WastageOverStock) ?? 0, Wp = d.Entries.Sum(e => (decimal?)e.WastageOverProduction) ?? 0,
                We = d.Entries.Sum(e => (decimal?)e.ExternalDamage) ?? 0, Wi = d.Entries.Sum(e => (decimal?)e.InternalDamage) ?? 0
            }).ToListAsync(ct);
        var userIds = days.Select(d => d.ClosedBy).Where(u => u != null).Distinct().ToList();
        var names = await _users.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email }).ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email ?? "" : u.FullName, ct);
        var start = await BranchInventoryQueries.BranchStartAsync(_context, bid, ct);

        var rows = new List<BranchInventoryHistoryRow>();
        var last = to.AddDays(-1) < today ? to.AddDays(-1) : today;
        for (var d = last; d >= from; d = d.AddDays(-1))
        {
            var x = days.FirstOrDefault(r => r.BusinessDate == d);
            if (x is null && (start is null || d < start))
                continue; // before the branch started its inventory: nothing to list
            rows.Add(x is null
                ? new BranchInventoryHistoryRow { Date = d, Exists = false, Status = BranchInventoryDayStatus.Open }
                : new BranchInventoryHistoryRow
                {
                    Date = d, Exists = true, Status = x.Status, Items = x.Items, Counted = x.Counted, WithVariance = x.WithVariance,
                    WastageOverStock = x.Ws, WastageOverProduction = x.Wp, ExternalDamage = x.We, InternalDamage = x.Wi,
                    ClosedBy = x.ClosedBy is string cb ? names.GetValueOrDefault(cb) : null, ClosedAt = x.ClosedAt, Reopens = x.Reopens
                });
        }

        return View(new BranchInventoryHistoryViewModel
        {
            BranchId = bid,
            BranchName = branches.First(b => b.Id == bid).Label,
            Branches = branches,
            Month = from,
            Rows = rows
        });
    }
}
