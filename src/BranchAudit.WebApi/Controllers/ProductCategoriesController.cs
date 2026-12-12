using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>2026-11-28: «تصنيفات المنيو» — name, English name, order, on/off (soft; off = its products leave every menu).
/// ManageProducts.</summary>
[Authorize(Policy = Policies.ManageProducts)]
public class ProductCategoriesController : Controller
{
    private readonly IApplicationDbContext _context;

    public ProductCategoriesController(IApplicationDbContext context) => _context = context;

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await BuildAsync(new List<string>(), ct));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int? id, string? name, string? nameEn, int? sortOrder, CancellationToken ct)
    {
        name = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        nameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        var errors = new List<string>();
        if (name.Length == 0) errors.Add(UiText.T("اسم التصنيف مطلوب."));
        if (name.Length > 100 || nameEn?.Length > 100) errors.Add(UiText.T("اسم التصنيف أطول من 100 حرف."));
        ProductCategory? category = null;
        if (id is int cid && (category = await _context.ProductCategories.FirstOrDefaultAsync(c => c.Id == cid, ct)) is null)
            return NotFound();
        if (errors.Count == 0 && await _context.ProductCategories.AnyAsync(c => c.Name == name && c.Id != (id ?? 0), ct))
            errors.Add(UiText.T("التصنيف «{0}» موجود بالفعل.", name));
        if (errors.Count > 0)
            return View(nameof(Index), await BuildAsync(errors, ct));

        var now = DateTime.UtcNow;
        if (category is null)
        {
            var max = await _context.ProductCategories.Select(c => (int?)c.SortOrder).MaxAsync(ct) ?? 0;
            category = new ProductCategory { CreatedAt = now, CreatedBy = UserId, SortOrder = max + 10 };
            _context.ProductCategories.Add(category);
        }
        else
        {
            category.UpdatedAt = now;
            category.UpdatedBy = UserId;
        }
        category.Name = name;
        category.NameEn = nameEn;
        if (sortOrder is int so) category.SortOrder = so;
        await _context.SaveChangesAsync(ct);
        TempData["ToastSuccess"] = UiText.T("تم حفظ التصنيف «{0}».", name);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Toggle(int id, CancellationToken ct)
    {
        var c = await _context.ProductCategories.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null)
            return NotFound();
        c.IsActive = !c.IsActive;
        c.UpdatedAt = DateTime.UtcNow;
        c.UpdatedBy = UserId;
        await _context.SaveChangesAsync(ct);
        TempData["ToastSuccess"] = c.IsActive ? UiText.T("تم تفعيل التصنيف.") : UiText.T("تم إيقاف التصنيف — منتجاته اختفت من منيو كل الفروع.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<ProductCategoriesViewModel> BuildAsync(List<string> errors, CancellationToken ct) => new()
    {
        ErrorMessages = errors,
        Categories = await _context.ProductCategories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new ProductCategoryRow(c.Id, c.Name, c.NameEn, c.SortOrder, c.IsActive, c.Products.Count(p => p.IsActive))).ToListAsync(ct)
    };
}
