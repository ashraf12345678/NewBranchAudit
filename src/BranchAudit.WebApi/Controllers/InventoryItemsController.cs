using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Application.Menu;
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
/// 2026-11-22: Inventory — «الأصناف»: the item catalog grouped by section (search + filters), create / edit /
/// deactivate (soft delete only), the sections («الأقسام»: name, order, on/off) and the .xlsx import of sheet «01».
/// ManageInventoryItems (مدير الجودة + مدير المخزن). UOM fields are always re-read by UomParser on save.
/// </summary>
[Authorize(Policy = Policies.ManageInventoryItems)]
public class InventoryItemsController : Controller
{
    private const long MaxImportBytes = 10 * 1024 * 1024;

    private readonly IApplicationDbContext _context;
    private readonly IInventoryImportService _import;
    private readonly IAuthorizationService _authorization;

    public InventoryItemsController(IApplicationDbContext context, IInventoryImportService import, IAuthorizationService authorization)
    {
        _context = context;
        _import = import;
        _authorization = authorization;
    }

    /// <summary>2026-11-28: the unit bridge + cost fields (MenuAccess: ManageProducts ∪ ViewMenuCosts).</summary>
    private Task<bool> CanEditCostsAsync() => MenuAccess.CanSeeCostsAsync(_authorization, User);

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // ===================================================================== list

    [HttpGet]
    public async Task<IActionResult> Index(string? q, int? sectionId, ItemCategory? category, string? status, bool noErp, CancellationToken ct)
    {
        var vm = new ItemsIndexViewModel
        {
            Q = q?.Trim(), SectionId = sectionId, Category = category is ItemCategory c && Enum.IsDefined(c) ? c : null,
            Status = status is "inactive" or "all" ? status : "active", NoErp = noErp
        };
        var sections = await _context.ItemSections.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        vm.Sections = sections.Select(s => new OptionItem(s.Id, InventoryText.SectionName(s) + (s.IsActive ? "" : " (" + UiText.T("متوقف") + ")"))).ToList();

        var items = _context.InventoryItems.AsNoTracking();
        vm.Total = await items.CountAsync(ct);
        vm.WithoutErp = await items.CountAsync(i => i.ErpCode == null && i.IsActive, ct);
        if (vm.Status == "active") items = items.Where(i => i.IsActive);
        else if (vm.Status == "inactive") items = items.Where(i => !i.IsActive);
        if (vm.SectionId is int sid) items = items.Where(i => i.SectionId == sid);
        if (vm.Category is ItemCategory cat) items = items.Where(i => i.Category == cat);
        if (vm.NoErp) items = items.Where(i => i.ErpCode == null);
        if (!string.IsNullOrEmpty(vm.Q))
        {
            var term = vm.Q;
            items = items.Where(i => i.Name.Contains(term) || (i.NameEn != null && i.NameEn.Contains(term)) || (i.ErpCode != null && i.ErpCode.Contains(term)));
        }
        var rows = await items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);
        vm.Shown = rows.Count;
        vm.Groups = sections.Select(s => new ItemSectionGroup
        {
            SectionId = s.Id,
            Name = InventoryText.SectionName(s),
            Items = rows.Where(i => i.SectionId == s.Id).Select(i => new ItemRow
            {
                Id = i.Id, ErpCode = i.ErpCode, Name = InventoryText.ItemName(i), Category = i.Category, UomText = i.UomText,
                PackLabel = i.PackLabel, PackSize = i.PackSize, BaseUnit = i.BaseUnit, MinWarehouseQty = i.MinWarehouseQty, IsActive = i.IsActive
            }).ToList()
        }).Where(g => g.Items.Count > 0).ToList();
        return View(vm);
    }

    // ===================================================================== create / edit

    [HttpGet]
    public async Task<IActionResult> Create(int? sectionId, CancellationToken ct) =>
        View("Edit", await BuildEditAsync(new ItemInput { SectionId = sectionId }, true, new List<string>(), ct));

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var item = await _context.InventoryItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null)
            return NotFound();
        var input = new ItemInput
        {
            Id = item.Id, ErpCode = item.ErpCode, Name = item.Name, NameEn = item.NameEn, SectionId = item.SectionId,
            Category = item.Category, UomText = item.UomText, MinWarehouseQty = item.MinWarehouseQty, DefaultBranchMinQty = item.DefaultBranchMinQty, SortOrder = item.SortOrder,
            RecipeUnit = item.RecipeUnit, RecipeUnitsPerStockUnit = item.RecipeUnitsPerStockUnit, CostPerStockUnit = item.CostPerStockUnit
        };
        return View(await BuildEditAsync(input, item.IsActive, new List<string>(), ct));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(ItemInput input, CancellationToken ct)
    {
        InventoryItem? item = null;
        if (input.Id is int id)
        {
            item = await _context.InventoryItems.FirstOrDefaultAsync(i => i.Id == id, ct);
            if (item is null)
                return NotFound();
        }

        var errors = new List<string>();
        if (!ModelState.IsValid)
            errors.Add(UiText.T("فيه قيم مش أرقام صحيحة — راجع الخانات."));
        var name = ItemNames.Clean(input.Name);
        var nameEn = string.IsNullOrWhiteSpace(input.NameEn) ? null : ItemNames.Clean(input.NameEn);
        var erp = string.IsNullOrWhiteSpace(input.ErpCode) ? null : input.ErpCode.Trim();
        var uomText = UomParser.Clean(input.UomText);
        if (name.Length == 0) errors.Add(UiText.T("اسم الصنف مطلوب."));
        else if (name.Length > 200) errors.Add(UiText.T("اسم الصنف أطول من 200 حرف."));
        if (nameEn?.Length > 200) errors.Add(UiText.T("الاسم الإنجليزي أطول من 200 حرف."));
        if (erp?.Length > 50) errors.Add(UiText.T("كود ERP أطول من 50 حرف."));
        if (uomText.Length == 0) errors.Add(UiText.T("وحدة القياس مطلوبة."));
        else if (uomText.Length > 50) errors.Add(UiText.T("وحدة القياس أطول من 50 حرف."));
        if (!Enum.IsDefined(input.Category)) errors.Add(UiText.T("التصنيف مش صحيح."));
        if (input.SectionId is not int sectionId || !await _context.ItemSections.AnyAsync(s => s.Id == sectionId, ct))
            errors.Add(UiText.T("اختار القسم."));
        var min = input.MinWarehouseQty ?? 0m;
        if (!StockRequestRules.IsValidQuantity(min))
            errors.Add(UiText.T("الحد الأدنى لازم يكون رقم موجب (لحد 3 أرقام عشرية)."));
        var branchMin = input.DefaultBranchMinQty ?? 0m;
        if (!StockRequestRules.IsValidQuantity(branchMin))
            errors.Add(UiText.T("الحد الأدنى للفروع لازم يكون رقم موجب (لحد 3 أرقام عشرية)."));
        if (erp is not null && await _context.InventoryItems.AnyAsync(i => i.ErpCode == erp && i.Id != (input.Id ?? 0), ct))
            errors.Add(UiText.T("كود ERP «{0}» مستخدم لصنف تاني.", erp));
        var canEditCosts = await CanEditCostsAsync();
        var recipeUnit = string.IsNullOrWhiteSpace(input.RecipeUnit) ? null : input.RecipeUnit.Trim();
        if (canEditCosts)
            errors.AddRange(ItemCostService.Validate(recipeUnit, input.RecipeUnitsPerStockUnit, input.CostPerStockUnit));
        if (errors.Count > 0)
            return View("Edit", await BuildEditAsync(input, item?.IsActive ?? true, errors, ct));

        var now = DateTime.UtcNow;
        if (item is null)
        {
            item = new InventoryItem { CreatedAt = now, CreatedBy = UserId };
            _context.InventoryItems.Add(item);
        }
        else
        {
            item.UpdatedAt = now;
            item.UpdatedBy = UserId;
        }
        var uom = UomParser.Parse(uomText);
        item.ErpCode = erp;
        item.Name = name;
        item.NameEn = nameEn;
        item.SectionId = input.SectionId!.Value;
        item.Category = input.Category;
        item.UomText = uomText;
        item.PackLabel = uom.PackLabel;
        item.PackSize = uom.PackSize;
        item.BaseUnit = uom.BaseUnit;
        item.MinWarehouseQty = min;
        item.DefaultBranchMinQty = branchMin;
        item.SortOrder = input.SortOrder ?? item.SortOrder;
        if (canEditCosts)
        {
            ItemCostService.SetBridge(item, recipeUnit, input.RecipeUnitsPerStockUnit);
            ItemCostService.SetCost(_context, item, input.CostPerStockUnit, UserId, now);
        }
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return View("Edit", await BuildEditAsync(input, item.IsActive, new List<string> { UiText.T("كود ERP «{0}» مستخدم لصنف تاني.", erp ?? "") }, ct));
        }
        TempData["ToastSuccess"] = UiText.T("تم حفظ الصنف «{0}».", name);
        return RedirectToAction(nameof(Index), new { sectionId = item.SectionId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id, string? returnUrl, CancellationToken ct)
    {
        var item = await _context.InventoryItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null)
            return NotFound();
        item.IsActive = !item.IsActive; // soft delete only — old orders and movements still resolve the row
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedBy = UserId;
        await _context.SaveChangesAsync(ct);
        TempData["ToastSuccess"] = item.IsActive ? UiText.T("تم تفعيل الصنف.") : UiText.T("تم إيقاف الصنف — مش هيظهر في الطلبات الجديدة.");
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    private async Task<ItemEditViewModel> BuildEditAsync(ItemInput input, bool isActive, List<string> errors, CancellationToken ct)
    {
        var uom = string.IsNullOrWhiteSpace(input.UomText) ? null : UomParser.Parse(input.UomText);
        var vm = new ItemEditViewModel
        {
            Input = input,
            IsActive = isActive,
            ErrorMessages = errors,
            Uom = uom,
            Sections = (await _context.ItemSections.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct))
                .Select(s => new OptionItem(s.Id, InventoryText.SectionName(s))).ToList(),
            CanEditCosts = await CanEditCostsAsync()
        };
        if (vm.CanEditCosts)
        {
            // 2026-11-28: a SUGGESTION only (the user clicks «استخدم المقترح»); never filled silently.
            if (uom is not null && MenuRules.SuggestBridge(uom.PackSize, uom.BaseUnit) is { } s)
            {
                vm.SuggestUnit = s.Unit;
                vm.SuggestPerStockUnit = s.PerStockUnit;
            }
            if (input.Id is int id)
            {
                vm.CostChangedAt = await _context.InventoryItems.AsNoTracking().Where(i => i.Id == id).Select(i => i.CostChangedAt).FirstOrDefaultAsync(ct);
                vm.UsedInProducts = await _context.RecipeLines.AsNoTracking().Where(l => l.ItemId == id).Select(l => l.ProductId).Distinct().CountAsync(ct);
            }
        }
        return vm;
    }

    // ===================================================================== sections

    [HttpGet]
    public async Task<IActionResult> Sections(CancellationToken ct) => View(await BuildSectionsAsync(new List<string>(), ct));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSection(int? id, string? name, string? nameEn, int? sortOrder, CancellationToken ct)
    {
        name = ItemNames.Clean(name);
        nameEn = string.IsNullOrWhiteSpace(nameEn) ? null : ItemNames.Clean(nameEn);
        var errors = new List<string>();
        if (name.Length == 0) errors.Add(UiText.T("اسم القسم مطلوب."));
        if (name.Length > 100 || nameEn?.Length > 100) errors.Add(UiText.T("اسم القسم أطول من 100 حرف."));
        ItemSection? section = null;
        if (id is int sid && (section = await _context.ItemSections.FirstOrDefaultAsync(s => s.Id == sid, ct)) is null)
            return NotFound();
        if (errors.Count > 0)
            return View(nameof(Sections), await BuildSectionsAsync(errors, ct));

        var now = DateTime.UtcNow;
        if (section is null)
        {
            var maxOrder = await _context.ItemSections.Select(s => (int?)s.SortOrder).MaxAsync(ct) ?? 0;
            section = new ItemSection { CreatedAt = now, CreatedBy = UserId, SortOrder = maxOrder + 10 };
            _context.ItemSections.Add(section);
        }
        else
        {
            section.UpdatedAt = now;
            section.UpdatedBy = UserId;
        }
        section.Name = name;
        section.NameEn = nameEn;
        if (sortOrder is int order) section.SortOrder = order;
        await _context.SaveChangesAsync(ct);
        TempData["ToastSuccess"] = UiText.T("تم حفظ القسم «{0}».", name);
        return RedirectToAction(nameof(Sections));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleSection(int id, CancellationToken ct)
    {
        var section = await _context.ItemSections.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (section is null)
            return NotFound();
        section.IsActive = !section.IsActive;
        section.UpdatedAt = DateTime.UtcNow;
        section.UpdatedBy = UserId;
        await _context.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Sections));
    }

    private async Task<SectionsViewModel> BuildSectionsAsync(List<string> errors, CancellationToken ct) => new()
    {
        ErrorMessages = errors,
        Sections = await _context.ItemSections.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s => new SectionRow
            {
                Id = s.Id, Name = s.Name, NameEn = s.NameEn, SourceKey = s.SourceKey, SortOrder = s.SortOrder, IsActive = s.IsActive,
                ItemCount = s.Items.Count(i => i.IsActive)
            }).ToListAsync(ct)
    };

    // ===================================================================== import

    [HttpGet]
    public IActionResult Import() => View(new ImportViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxImportBytes + 1024 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, bool preview, CancellationToken ct)
    {
        var vm = new ImportViewModel();
        if (file is null || file.Length == 0)
            vm.ErrorMessages.Add(UiText.T("اختار ملف Excel الأول."));
        else if (!string.Equals(Path.GetExtension(file.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            vm.ErrorMessages.Add(UiText.T("الملف لازم يكون .xlsx."));
        else if (file.Length > MaxImportBytes)
            vm.ErrorMessages.Add(UiText.T("الملف أكبر من 10 م.ب."));
        if (vm.ErrorMessages.Count > 0)
            return View(vm);

        await using var stream = new MemoryStream();
        await file!.CopyToAsync(stream, ct);
        stream.Position = 0;
        vm.Report = await _import.ImportAsync(stream, Path.GetFileName(file.FileName), preview, UserId, await CanEditCostsAsync(), vm.ErrorMessages, ct);
        ViewData["Preview"] = preview;
        return View(vm);
    }

    // ===================================================================== 2026-11-28: «حدود الفروع» (branch minimums)

    /// <summary>Per-branch minimum per item: empty = the item's default (InventoryItem.DefaultBranchMinQty).</summary>
    [HttpGet]
    public async Task<IActionResult> BranchMinimums(int? branchId, CancellationToken ct) =>
        View(await BuildMinimumsAsync(branchId, ct));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveBranchMinimums(int branchId, Dictionary<int, decimal?> min, CancellationToken ct)
    {
        if (!await _context.Branches.AnyAsync(b => b.Id == branchId && b.IsActive, ct))
            return NotFound();
        var errors = new List<string>();
        foreach (var (_, v) in min)
            if (v is decimal d && !StockRequestRules.IsValidQuantity(d))
            {
                errors.Add(UiText.T("الحد الأدنى لازم يكون رقم موجب (لحد 3 أرقام عشرية)."));
                break;
            }
        if (errors.Count > 0)
        {
            var bad = await BuildMinimumsAsync(branchId, ct);
            bad.ErrorMessages = errors;
            return View("BranchMinimums", bad);
        }

        var existing = await _context.BranchItemMinimums.Where(m => m.BranchId == branchId).ToDictionaryAsync(m => m.ItemId, ct);
        var validItems = (await _context.InventoryItems.AsNoTracking().Where(i => min.Keys.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct)).ToHashSet();
        var now = DateTime.UtcNow;
        foreach (var (itemId, value) in min.Where(kv => validItems.Contains(kv.Key)))
        {
            if (existing.TryGetValue(itemId, out var row))
            {
                if (row.MinQty == value) continue;
                if (value is null) { _context.BranchItemMinimums.Remove(row); continue; }
                row.MinQty = value;
                row.UpdatedAt = now;
                row.UpdatedBy = UserId;
            }
            else if (value is not null)
                _context.BranchItemMinimums.Add(new BranchItemMinimum { BranchId = branchId, ItemId = itemId, MinQty = value, UpdatedAt = now, UpdatedBy = UserId });
        }
        await _context.SaveChangesAsync(ct);
        TempData["ToastSuccess"] = UiText.T("تم حفظ حدود الفرع.");
        return RedirectToAction(nameof(BranchMinimums), new { branchId });
    }

    private async Task<BranchMinimumsViewModel> BuildMinimumsAsync(int? branchId, CancellationToken ct)
    {
        var english = UiLanguage.IsEnglish;
        var branches = await _context.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.Name)
            .Select(b => new OptionItem(b.Id, english && b.NameEn != null ? b.NameEn : b.Name)).ToListAsync(ct);
        var vm = new BranchMinimumsViewModel { Branches = branches };
        if (branches.Count == 0)
            return vm;
        vm.BranchId = branchId is int b && branches.Any(x => x.Id == b) ? b : branches[0].Id;
        var overrides = await _context.BranchItemMinimums.AsNoTracking().Where(m => m.BranchId == vm.BranchId)
            .ToDictionaryAsync(m => m.ItemId, m => m.MinQty, ct);
        var balances = await BranchInventoryQueries.BranchBalancesAsync(_context, vm.BranchId, ct);
        var items = await _context.InventoryItems.AsNoTracking().Include(i => i.Section).Where(i => i.IsActive && i.Section.IsActive)
            .OrderBy(i => i.Section.SortOrder).ThenBy(i => i.SectionId).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);
        vm.Rows = items.Select(i => new BranchMinimumRow
        {
            ItemId = i.Id, SectionName = InventoryText.SectionName(i.Section), Name = InventoryText.ItemName(i), ErpCode = i.ErpCode,
            UomText = i.UomText, DefaultMin = i.DefaultBranchMinQty, Override = overrides.GetValueOrDefault(i.Id),
            Balance = balances.GetValueOrDefault(i.Id)
        }).ToList();
        return vm;
    }
}
