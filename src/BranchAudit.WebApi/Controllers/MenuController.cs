using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: «المنيو» (mockup 4) — the company menu as cards by category: image, name, sizes + prices and, only for
/// cost viewers (MenuAccess), cost % and recipe status. Optional branch (ViewMenu scope) = that branch's effective prices and
/// availability (MenuQueries). Also serves the private product image (ViewMenu ∪ ManageProducts ∪ ManageBranchMenu).
/// </summary>
[Authorize]
public class MenuController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IMenuMetricsService _metrics;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IStockRequestService _requests;
    private readonly IFileStorageService _storage;

    public MenuController(IApplicationDbContext context, IMenuMetricsService metrics, IAuthorizationService authorization, IOrgScopeService scope,
        IStockRequestService requests, IFileStorageService storage)
    {
        _context = context;
        _metrics = metrics;
        _authorization = authorization;
        _scope = scope;
        _requests = requests;
        _storage = storage;
    }

    private async Task<bool> HoldsAsync(string policy) => (await _authorization.AuthorizeAsync(User, policy)).Succeeded;

    [HttpGet]
    [Authorize(Policy = Policies.ViewMenu)]
    public async Task<IActionResult> Index(string? q, int? categoryId, string? status, int? branchId, CancellationToken ct)
    {
        var vm = new MenuIndexViewModel
        {
            Q = q?.Trim(), CategoryId = categoryId, Status = status is "inactive" or "all" ? status : "active",
            CanSeeCosts = await MenuAccess.CanSeeCostsAsync(_authorization, User),
            CanManage = await HoldsAsync(Policies.ManageProducts),
            Settings = await _metrics.SettingsAsync(ct),
            Branches = await _requests.BranchesForAsync(User, Policies.ViewMenu, ct)
        };
        if (branchId is int b)
        {
            if (!(await _scope.ScopeAsync(User, Policies.ViewMenu)).AllowsBranch(b) || vm.Branches.All(x => x.Id != b))
                return Forbid();
            vm.BranchId = b;
            vm.BranchName = vm.Branches.First(x => x.Id == b).Label;
        }
        else if (!(await _scope.ScopeAsync(User, Policies.ViewMenu)).IsAll && vm.Branches.Count > 0)
        {
            // a branch-scoped viewer (مدير فرع) sees his branch's menu by default
            vm.BranchId = vm.Branches[0].Id;
            vm.BranchName = vm.Branches[0].Label;
        }

        var products = await _metrics.ProductsAsync(ct);
        vm.Kpis = _metrics.Kpis(products, vm.Settings.Options);
        var effective = await MenuQueries.ForBranchAsync(_context, vm.BranchId, ct);
        var filtered = products.Where(p => vm.Status switch { "inactive" => !p.IsOnMenu, "all" => true, _ => p.IsOnMenu }).ToList();
        if (!string.IsNullOrEmpty(vm.Q))
            filtered = filtered.Where(p => p.Name.Contains(vm.Q, StringComparison.OrdinalIgnoreCase) || (p.Code?.Contains(vm.Q, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        vm.AllCount = filtered.Count;
        vm.Chips = filtered.GroupBy(p => new { p.CategoryId, p.CategoryName, p.CategorySort }).OrderBy(g => g.Key.CategorySort).ThenBy(g => g.Key.CategoryId)
            .Select(g => new MenuCategoryChip(g.Key.CategoryId, g.Key.CategoryName, g.Count())).ToList();
        if (vm.CategoryId is int cid) filtered = filtered.Where(p => p.CategoryId == cid).ToList();
        vm.Cards = filtered.Select(p => new MenuCard
        {
            Product = p,
            Available = p.IsOnMenu && p.Sizes.Any(s => effective.TryGetValue(s.SizeId, out var e) && e.IsAvailable),
            CostTone = MenuText.CostTone(p.IsComplete ? p.Base?.CostPercent : null, vm.Settings.Options),
            Sizes = p.Sizes.Select(s =>
            {
                var e = effective.GetValueOrDefault(s.SizeId);
                return new MenuCardSize { Name = s.Name, Price = e?.Price ?? s.Price, CustomPrice = e?.HasCustomPrice ?? false, IsBase = s.IsBase };
            }).ToList()
        }).ToList();
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> ProductImage(int id, CancellationToken ct)
    {
        if (!await HoldsAsync(Policies.ViewMenu) && !await HoldsAsync(Policies.ManageProducts) && !await HoldsAsync(Policies.ManageBranchMenu))
            return Forbid();
        var p = await _context.Products.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.ImageFile, x.ImageContentType }).FirstOrDefaultAsync(ct);
        if (p?.ImageFile is null)
            return NotFound();
        var path = _storage.GetPrivateFilePath(p.ImageFile);
        if (path is null)
            return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return PhysicalFile(path, p.ImageContentType ?? "image/jpeg");
    }
}
