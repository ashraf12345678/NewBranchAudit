using System.Globalization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: Inventory phase 2 — «ملخص الشهر» (Monthly + MonthlyExport) and «تقرير الطلبات والاستلام» (Orders +
/// OrdersExport). Every number = IInventoryReportService (ViewBranchInventory scope ∩ IBranchAccessService); a branch
/// outside the scope → 403.
/// </summary>
[Authorize(Policy = Policies.ViewBranchInventory)]
public class InventoryReportsController : Controller
{
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private readonly IInventoryReportService _reports;
    private readonly IBranchInventoryService _days;
    private readonly IApplicationDbContext _context;

    public InventoryReportsController(IInventoryReportService reports, IBranchInventoryService days, IApplicationDbContext context)
    {
        _reports = reports;
        _days = days;
        _context = context;
    }

    private DateOnly MonthOf(string? month) =>
        BranchInventoryController.ParseMonth(month) ?? InventoryReportService.MonthStart(_days.BusinessToday());

    private async Task<(InventoryMonthlyFilter Filter, List<OptionItem> Branches, bool CanPickAll)?> FilterAsync(int? branchId, string? month,
        int? sectionId, string? q, bool moved, CancellationToken ct)
    {
        var (branches, canPickAll) = await _reports.BranchesAsync(User, ct);
        if (branches.Count == 0)
            return null;
        var bid = branchId ?? (canPickAll ? 0 : branches[0].Id);
        return (new InventoryMonthlyFilter { BranchId = bid, Month = MonthOf(month), SectionId = sectionId, Q = q, Moved = moved }, branches, canPickAll);
    }

    [HttpGet]
    public async Task<IActionResult> Monthly(int? branchId, string? month, int? sectionId, string? q, bool moved, CancellationToken ct)
    {
        var f = await FilterAsync(branchId, month, sectionId, q, moved, ct);
        if (f is null) return Forbid();
        var report = await _reports.MonthlyAsync(User, f.Value.Filter, ct);
        if (report is null) return Forbid();
        var sections = await _context.ItemSections.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .ToListAsync(ct);
        return View(new InventoryMonthlyViewModel
        {
            Filter = f.Value.Filter, Branches = f.Value.Branches, CanPickAll = f.Value.CanPickAll, Report = report,
            Sections = sections.Select(s => new OptionItem(s.Id, InventoryText.SectionName(s))).ToList()
        });
    }

    [HttpGet]
    public async Task<IActionResult> MonthlyExport(int? branchId, string? month, int? sectionId, string? q, bool moved, CancellationToken ct)
    {
        var f = await FilterAsync(branchId, month, sectionId, q, moved, ct);
        if (f is null) return Forbid();
        var report = await _reports.MonthlyAsync(User, f.Value.Filter, ct);
        if (report is null) return Forbid();
        var name = $"inventory-summary-{f.Value.Filter.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}.xlsx";
        return File(_reports.MonthlyExcel(report, f.Value.Filter), XlsxType, name);
    }

    [HttpGet]
    public async Task<IActionResult> Orders(int? branchId, string? month, CancellationToken ct)
    {
        var (branches, _) = await _reports.BranchesAsync(User, ct);
        if (branches.Count == 0) return Forbid();
        var bid = branchId ?? branches[0].Id;
        var m = MonthOf(month);
        var report = await _reports.OrdersAsync(User, bid, m, ct);
        if (report is null) return Forbid();
        return View(new InventoryOrdersViewModel { BranchId = bid, Month = m, Branches = branches, Report = report });
    }

    [HttpGet]
    public async Task<IActionResult> OrdersExport(int? branchId, string? month, CancellationToken ct)
    {
        var (branches, _) = await _reports.BranchesAsync(User, ct);
        if (branches.Count == 0) return Forbid();
        var bid = branchId ?? branches[0].Id;
        var m = MonthOf(month);
        var report = await _reports.OrdersAsync(User, bid, m, ct);
        if (report is null) return Forbid();
        return File(_reports.OrdersExcel(report, m), XlsxType, $"orders-receipt-{m.ToString("yyyy-MM", CultureInfo.InvariantCulture)}.xlsx");
    }
}
