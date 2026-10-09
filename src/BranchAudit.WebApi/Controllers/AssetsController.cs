using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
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
/// 2026-10-06: Maintenance module, phase 1 — «الأصول والمعدات»: list + add/edit, in the existing admin
/// pages' style (no design exists; design C, the branches &amp; assets page, is phase 3).
/// Policies.ManageWorkOrders (MaintenanceManager). Assets are maintenance master data for every active
/// branch. Soft delete only (status «غير نشط»).
/// </summary>
[Authorize(Policy = Policies.ManageWorkOrders)]
public class AssetsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IMaintenanceSettingsService _settings;

    public AssetsController(IApplicationDbContext context, IMaintenanceSettingsService settings)
    {
        _context = context;
        _settings = settings;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, string? q)
    {
        var query = _context.Assets.AsQueryable();
        if (branchId.HasValue)
            query = query.Where(a => a.BranchId == branchId.Value);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(a => a.Code.Contains(term) || a.Name.Contains(term));
        }

        var rows = await query
            .OrderBy(a => a.Branch.Name).ThenBy(a => a.Code)
            .Select(a => new AssetRow
            {
                Id = a.Id,
                Code = a.Code,
                Name = a.Name,
                BranchName = UiLanguage.IsEnglish && a.Branch.NameEn != null ? a.Branch.NameEn : a.Branch.Name,
                CategoryName = UiLanguage.IsEnglish && a.Category.NameEn != null ? a.Category.NameEn : a.Category.Name,
                PurchaseYear = a.PurchaseYear,
                Status = a.Status,
                WarrantyUntil = a.WarrantyUntil,
                ReplacementCost = a.ReplacementCost,
                IsActive = a.IsActive
            })
            .ToListAsync();

        return View(new AssetsIndexViewModel
        {
            Assets = rows,
            Branches = await BranchOptionsAsync(null),
            FilterBranchId = branchId,
            Search = q,
            Settings = await _settings.GetAsync()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(int? branchId)
    {
        var vm = new AssetFormViewModel { BranchId = branchId ?? 0 };
        return View(await FillAsync(vm));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(AssetFormViewModel input)
    {
        var errors = await ValidateAsync(input, null);
        if (errors.Count > 0)
        {
            input.ErrorMessages = errors;
            return View(await FillAsync(input));
        }

        var branch = await _context.Branches.FirstAsync(b => b.Id == input.BranchId);
        var code = string.IsNullOrWhiteSpace(input.Code) ? await NextCodeAsync(branch) : input.Code.Trim();

        var asset = new Asset { CreatedAt = DateTime.UtcNow, CreatedBy = UserId };
        Apply(asset, input, code);
        _context.Assets.Add(asset);
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تمت إضافة الأصل {0}.", code);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var a = await _context.Assets.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null)
            return NotFound();

        var vm = new AssetFormViewModel
        {
            Id = a.Id,
            BranchId = a.BranchId,
            Code = a.Code,
            Name = a.Name,
            CategoryId = a.CategoryId,
            PurchaseYear = a.PurchaseYear,
            Status = a.Status,
            WarrantyUntil = a.WarrantyUntil,
            ReplacementCost = a.ReplacementCost,
            Notes = a.Notes,
            IsActive = a.IsActive
        };
        return View(await FillAsync(vm));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(AssetFormViewModel input)
    {
        if (input.Id is null)
            return NotFound();
        var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == input.Id.Value);
        if (asset is null)
            return NotFound();

        var errors = await ValidateAsync(input, asset);
        if (errors.Count > 0)
        {
            input.ErrorMessages = errors;
            return View(nameof(Edit), await FillAsync(input));
        }

        var code = string.IsNullOrWhiteSpace(input.Code) ? asset.Code : input.Code.Trim();
        Apply(asset, input, code);
        asset.UpdatedAt = DateTime.UtcNow;
        asset.UpdatedBy = UserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حفظ بيانات الأصل.");
        return RedirectToAction(nameof(Index));
    }

    private string? UserId => User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    private static void Apply(Asset asset, AssetFormViewModel input, string code)
    {
        asset.BranchId = input.BranchId;
        asset.Code = code;
        asset.Name = input.Name.Trim();
        asset.CategoryId = input.CategoryId;
        asset.PurchaseYear = input.PurchaseYear;
        asset.Status = input.Status;
        asset.WarrantyUntil = input.WarrantyUntil;
        asset.ReplacementCost = input.ReplacementCost.HasValue ? Math.Round(input.ReplacementCost.Value, 2) : null;
        asset.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        asset.IsActive = input.IsActive;
    }

    private async Task<List<string>> ValidateAsync(AssetFormViewModel input, Asset? existing)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(input.Name))
            errors.Add(UiText.T("لازم تكتب اسم الأصل."));
        else if (input.Name.Trim().Length > 200)
            errors.Add(UiText.T("اسم الأصل طويل جدًا."));

        // A new asset needs an active branch; an existing one may keep its (now inactive) branch.
        if (!await _context.Branches.AnyAsync(b => b.Id == input.BranchId && (b.IsActive || (existing != null && b.Id == existing.BranchId))))
            errors.Add(UiText.T("لازم تختار الفرع."));

        if (!await _context.MaintenanceCategories.AnyAsync(c => c.Id == input.CategoryId && (c.IsActive || (existing != null && c.Id == existing.CategoryId))))
            errors.Add(UiText.T("لازم تختار تصنيف الصيانة."));

        if (!Enum.IsDefined(input.Status))
            errors.Add(UiText.T("حالة الأصل غير صحيحة."));

        if (input.PurchaseYear is int year && (year < 1950 || year > AppClock.Today.Year + 1))
            errors.Add(UiText.T("سنة الشراء غير صحيحة."));

        if (input.ReplacementCost is < 0)
            errors.Add(UiText.T("تكلفة الاستبدال لازم تكون صفر أو أكثر."));

        if (!string.IsNullOrWhiteSpace(input.Code))
        {
            var code = input.Code.Trim();
            if (code.Length > 40)
                errors.Add(UiText.T("كود الأصل طويل جدًا."));
            else if (await _context.Assets.AnyAsync(a => a.Code == code && (existing == null || a.Id != existing.Id)))
                errors.Add(UiText.T("كود الأصل {0} مستخدم لأصل تاني.", code));
        }

        return errors;
    }

    /// <summary>AS-{Branch.Code}-NNN, or AS-B{BranchId}-NNN when the branch has no code (decided 2026-10-06).</summary>
    private async Task<string> NextCodeAsync(Branch branch)
    {
        var prefix = string.IsNullOrWhiteSpace(branch.Code) ? $"AS-B{branch.Id}-" : $"AS-{branch.Code.Trim()}-";
        var existing = await _context.Assets.Where(a => a.Code.StartsWith(prefix)).Select(a => a.Code).ToListAsync();
        var next = existing
            .Select(c => int.TryParse(c[prefix.Length..], out var n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max() + 1;

        var code = $"{prefix}{next:000}";
        // A hand-typed code elsewhere could already hold this exact value — step past it.
        while (await _context.Assets.AnyAsync(a => a.Code == code))
            code = $"{prefix}{++next:000}";
        return code;
    }

    private async Task<AssetFormViewModel> FillAsync(AssetFormViewModel vm)
    {
        vm.Branches = await BranchOptionsAsync(vm.Id.HasValue ? vm.BranchId : null);
        vm.Categories = await _context.MaintenanceCategories
            .Where(c => c.IsActive || c.Id == vm.CategoryId)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new MaintenanceOption { Id = c.Id, Name = UiLanguage.IsEnglish && c.NameEn != null ? c.NameEn : c.Name })
            .ToListAsync();
        vm.Settings = await _settings.GetAsync();
        return vm;
    }

    private async Task<List<MaintenanceOption>> BranchOptionsAsync(int? keepBranchId) =>
        await _context.Branches
            .Where(b => b.IsActive || b.Id == keepBranchId)
            .OrderBy(b => b.Name)
            .Select(b => new MaintenanceOption { Id = b.Id, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name })
            .ToListAsync();
}
