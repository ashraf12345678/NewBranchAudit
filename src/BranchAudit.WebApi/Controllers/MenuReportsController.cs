using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: «تكلفة المنتجات» (+ Excel = the same rows as the screen) and «أين يُستخدم الصنف». Every number =
/// IMenuMetricsService. Cost viewers only (MenuAccess: ViewMenuCosts ∪ ManageProducts).
/// </summary>
[Authorize]
public class MenuReportsController : Controller
{
    private readonly IMenuMetricsService _metrics;
    private readonly IAuthorizationService _authorization;
    private readonly UserManager<ApplicationUser> _users;

    public MenuReportsController(IMenuMetricsService metrics, IAuthorizationService authorization, UserManager<ApplicationUser> users)
    {
        _metrics = metrics;
        _authorization = authorization;
        _users = users;
    }

    [HttpGet]
    public async Task<IActionResult> Costs(CostReportFilter filter, CancellationToken ct)
    {
        if (!await MenuAccess.CanSeeCostsAsync(_authorization, User))
            return Forbid();
        return View(await _metrics.CostReportAsync(filter ?? new CostReportFilter(), ct));
    }

    [HttpGet]
    public async Task<IActionResult> CostsExcel(CostReportFilter filter, CancellationToken ct)
    {
        if (!await MenuAccess.CanSeeCostsAsync(_authorization, User))
            return Forbid();
        var vm = await _metrics.CostReportAsync(filter ?? new CostReportFilter(), ct);
        return File(_metrics.CostExcel(vm), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"product-costs-{BranchAudit.Domain.Common.AppClock.Today:yyyy-MM-dd}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> ItemUsage(int itemId, CancellationToken ct)
    {
        if (!await MenuAccess.CanSeeCostsAsync(_authorization, User))
            return Forbid();
        var vm = await _metrics.ItemUsageAsync(itemId, ct);
        if (vm is null)
            return NotFound();
        var ids = vm.History.Select(h => h.UserId).Distinct().ToList();
        var names = await _users.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        foreach (var h in vm.History) h.UserName = names.GetValueOrDefault(h.UserId, "—");
        ViewData["CanEditItem"] = (await _authorization.AuthorizeAsync(User, Policies.ManageInventoryItems)).Succeeded;
        return View(vm);
    }
}
