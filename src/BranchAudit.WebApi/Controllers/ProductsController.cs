using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: «المنتجات والوصفات» — the product list and the recipe editor (mockup 3: product header, sizes + price + cost +
/// margin, ingredients, live totals, one POST). Every rule lives in IProductService; costs = IMenuMetricsService.
/// ManageProducts (مدير الجودة).
/// </summary>
[Authorize(Policy = Policies.ManageProducts)]
public class ProductsController : Controller
{
    private const long MaxImageBytes = 10 * 1024 * 1024;

    private readonly IProductService _products;
    private readonly IMenuMetricsService _metrics;
    private readonly IAuthorizationService _authorization;

    public ProductsController(IProductService products, IMenuMetricsService metrics, IAuthorizationService authorization)
    {
        _products = products;
        _metrics = metrics;
        _authorization = authorization;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? status, CancellationToken ct)
    {
        var vm = new ProductsIndexViewModel
        {
            Status = status is "inactive" or "all" ? status : "active",
            CanSeeCosts = await MenuAccess.CanSeeCostsAsync(_authorization, User),
            Settings = await _metrics.SettingsAsync(ct)
        };
        vm.Products = (await _metrics.ProductsAsync(ct))
            .Where(p => vm.Status switch { "inactive" => !p.IsOnMenu, "all" => true, _ => p.IsOnMenu }).ToList();
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct) => View("Edit", await _products.EditAsync(User, null, ct));

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var vm = await _products.EditAsync(User, id, ct);
        return vm is null ? NotFound() : View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxImageBytes + 1024 * 1024)]
    public async Task<IActionResult> Save(ProductInput input, IFormFile? image, CancellationToken ct)
    {
        input ??= new ProductInput();
        var result = ModelState.IsValid
            ? await _products.SaveAsync(User, input, image, ct)
            : StockResult.NotAllowed(UiText.T("فيه قيم مش أرقام صحيحة — راجع الخانات."));
        if (result.Status == 404)
            return NotFound();
        if (!result.Ok)
            return View("Edit", await _products.RebuildAsync(User, input, result.Errors, ct));
        TempData["ToastSuccess"] = result.Message;
        return RedirectToAction(nameof(Edit), new { id = result.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Copy(int id, CancellationToken ct)
    {
        var result = await _products.CopyAsync(User, id, ct);
        if (result.Status == 404)
            return NotFound();
        TempData["ToastSuccess"] = result.Message;
        return RedirectToAction(nameof(Edit), new { id = result.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id, string? returnUrl, CancellationToken ct)
    {
        var result = await _products.ToggleActiveAsync(User, id, ct);
        if (result.Status == 404)
            return NotFound();
        TempData["ToastSuccess"] = result.Message;
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Edit), new { id });
    }
}
