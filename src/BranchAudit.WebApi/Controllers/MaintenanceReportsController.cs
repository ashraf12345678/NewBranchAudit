using System.Globalization;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-06: Maintenance module, phase 5 — «تقرير الصيانة والمصروفات» (design 6). Policies.ViewMaintenance, read-only
/// for everyone (no POSTs). Filters live in the query string (period = week|month|custom, from, to, branchId) so a
/// report can be shared as a link. Export = one CSV (UTF-8 BOM); «تحميل PDF» = the browser's print → save as PDF
/// (print stylesheet), no server-side PDF library. All numbers: IMaintenanceReportService → IMaintenanceMetricsService.
/// </summary>
[Authorize(Policy = Policies.ViewMaintenance)]
public class MaintenanceReportsController : Controller
{
    private readonly IMaintenanceReportService _reports;

    public MaintenanceReportsController(IMaintenanceReportService reports)
    {
        _reports = reports;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? period, DateOnly? from, DateOnly? to, int? branchId) =>
        View(await _reports.BuildAsync(MaintenanceReportPeriod.Resolve(period, from, to), branchId));

    [HttpGet]
    public async Task<IActionResult> Export(string? period, DateOnly? from, DateOnly? to, int? branchId)
    {
        var p = MaintenanceReportPeriod.Resolve(period, from, to);
        var vm = await _reports.BuildAsync(p, branchId);
        var fileName = UiText.T("تقرير الصيانة - {0} - {1}.csv", vm.BranchName ?? UiText.T("كل الفروع"),
            $"{p.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}_{p.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        return File(_reports.BuildCsv(vm), "text/csv; charset=utf-8", string.Concat(fileName.Split(Path.GetInvalidFileNameChars())));
    }
}
