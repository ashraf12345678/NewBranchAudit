using System.Globalization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-21: «ملخص المبيعات» (docs/design/sales/sales-summary.png) — ViewSales. Period (day / week / month / quarter /
/// year / custom), branches multi-select (empty = every branch in scope; any ?br= outside the scope → 403), shift,
/// payment, channel tabs, app chips. Numbers = APPROVED entries only, all from ISalesMetricsService.SummaryAsync.
/// Index = full page; Results = the body swapped by sales-filters.js; Export = CSV.
/// «حالة التسوية» (settlement / المستحق) is intentionally NOT built in this phase — no settlement data is collected
/// yet (extension point: SalesApp.SettlementCycle + a future settlement table; see MemoryClaude/sales.md).
/// </summary>
[Authorize(Policy = Policies.ViewSales)]
public class SalesSummaryController : Controller
{
    private readonly ISalesMetricsService _metrics;
    private readonly IBranchAccessService _branchAccess;
    private readonly IMoneySettingsService _money;

    public SalesSummaryController(ISalesMetricsService metrics, IBranchAccessService branchAccess, IMoneySettingsService money)
    {
        _metrics = metrics;
        _branchAccess = branchAccess;
        _money = money;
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
        var name = UiText.T("ملخص المبيعات {0} - {1}.csv", vm.Data.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            vm.Data.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return File(SalesCsv.Summary(vm.Data), "text/csv; charset=utf-8", string.Concat(name.Split(Path.GetInvalidFileNameChars())));
    }

    private async Task<SalesSummaryViewModel?> BuildAsync(SalesFilter filter, CancellationToken ct)
    {
        filter.Normalize(summary: true);
        foreach (var b in filter.Br)
            if (!await _branchAccess.CanAccessBranchAsync(b))
                return null;

        return new SalesSummaryViewModel
        {
            Filter = filter,
            Branches = await _metrics.BranchesAsync(ct),
            Data = await _metrics.SummaryAsync(filter.Br, filter, ct),
            Money = await _money.GetAsync(ct)
        };
    }
}
