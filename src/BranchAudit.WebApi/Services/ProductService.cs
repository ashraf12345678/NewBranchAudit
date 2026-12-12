using System.Security.Claims;
using System.Text.Json;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Menu;
using BranchAudit.Domain.Entities;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public interface IProductService
{
    /// <summary>The editor for a saved product (null = unknown id) or a new one (id null).</summary>
    Task<ProductEditViewModel?> EditAsync(ClaimsPrincipal user, int? id, CancellationToken ct);

    /// <summary>The editor again with the typed input + errors (after a failed save).</summary>
    Task<ProductEditViewModel> RebuildAsync(ClaimsPrincipal user, ProductInput input, List<string> errors, CancellationToken ct);

    /// <summary>One POST: product details + sizes + base recipe + per-size overrides (+ optional image). Writes a
    /// RecipeVersion when the recipe changed. Status 200 (Id) / 400 (Errors) / 404.</summary>
    Task<StockResult> SaveAsync(ClaimsPrincipal user, ProductInput input, IFormFile? image, CancellationToken ct);

    /// <summary>«نسخ المنتج»: a new, INACTIVE product with the same sizes, recipe and overrides (no code).</summary>
    Task<StockResult> CopyAsync(ClaimsPrincipal user, int id, CancellationToken ct);

    Task<StockResult> ToggleActiveAsync(ClaimsPrincipal user, int id, CancellationToken ct);
}

/// <summary>
/// 2026-11-28: THE only place a product, its sizes and its recipe change (menu & recipes, phase 3). Rules (validation —
/// MenuRules): name required; code unique when given; ≥1 size (none → one implicit «عادي», factor 1.000); sizes ≤ 6 with
/// unique names, factor &gt; 0 (3 decimals), price ≥ 0 (2 decimals); recipe ≤ 40 lines, quantity &gt; 0 (4 decimals), no
/// duplicate item, only ACTIVE items with a CONFIRMED unit bridge (else «أكمل بيانات الوحدة للصنف»); overrides only for items
/// in the recipe. An ingredient with no cost never blocks — the cost shows «غير مكتمل». Removed sizes are deactivated (soft —
/// branch prices and old versions still resolve them); recipe lines are replaced as a set and the snapshot goes to
/// RecipeVersion (only when the recipe — lines, size factors, overrides — differs from the last version).
/// Callers hold ManageProducts (controller policy).
/// </summary>
public class ProductService : IProductService
{
    public const string ImageFolder = "menu";

    private readonly IApplicationDbContext _context;
    private readonly IMenuMetricsService _metrics;
    private readonly IAuthorizationService _authorization;
    private readonly ITaskAttachmentService _uploads;
    private readonly UserManager<ApplicationUser> _users;
    private readonly LinkGenerator _links;

    public ProductService(IApplicationDbContext context, IMenuMetricsService metrics, IAuthorizationService authorization,
        ITaskAttachmentService uploads, UserManager<ApplicationUser> users, LinkGenerator links)
    {
        _context = context;
        _metrics = metrics;
        _authorization = authorization;
        _uploads = uploads;
        _users = users;
        _links = links;
    }

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // ===================================================================== editor

    public async Task<ProductEditViewModel?> EditAsync(ClaimsPrincipal user, int? id, CancellationToken ct)
    {
        if (id is null)
        {
            var input = new ProductInput { Sizes = { new ProductSizeInput { Name = "عادي", NameEn = "Regular", Factor = 1m, Price = 0m } } };
            return await BuildAsync(user, input, true, false, null, new List<string>(), ct);
        }
        var p = await _context.Products.AsNoTracking().Include(x => x.Category).Include(x => x.Sizes).ThenInclude(s => s.Overrides)
            .Include(x => x.RecipeLines).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null)
            return null;
        var sizes = p.Sizes.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var model = new ProductInput
        {
            Id = p.Id, Name = p.Name, NameEn = p.NameEn, Code = p.Code, Description = p.Description, CategoryId = p.CategoryId, SortOrder = p.SortOrder,
            Sizes = sizes.Select(s => new ProductSizeInput { Id = s.Id, Name = s.Name, NameEn = s.NameEn, Factor = s.SizeFactor, Price = s.BasePrice }).ToList(),
            Lines = p.RecipeLines.OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
                .Select(l => new RecipeLineInput { ItemId = l.ItemId, Quantity = l.Quantity, Scales = l.ScalesWithSize, Note = l.Note }).ToList(),
            Overrides = sizes.SelectMany((s, i) => s.Overrides.Select(o => new RecipeOverrideInput { SizeIndex = i, ItemId = o.ItemId, Quantity = o.Quantity })).ToList()
        };
        var settings = await _metrics.SettingsAsync(ct);
        var saved = MenuMetricsService.Cost(p, await _metrics.CostingItemsAsync(ct), settings);
        return await BuildAsync(user, model, p.IsActive, p.ImageFile != null, saved, new List<string>(), ct);
    }

    public async Task<ProductEditViewModel> RebuildAsync(ClaimsPrincipal user, ProductInput input, List<string> errors, CancellationToken ct)
    {
        Product? p = input.Id is int id ? await _context.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) : null;
        return await BuildAsync(user, input, p?.IsActive ?? true, p?.ImageFile != null, null, errors, ct);
    }

    private async Task<ProductEditViewModel> BuildAsync(ClaimsPrincipal user, ProductInput input, bool isActive, bool hasImage, ProductCostInfo? saved,
        List<string> errors, CancellationToken ct)
    {
        var canSeeCosts = await MenuAccess.CanSeeCostsAsync(_authorization, user);
        var categories = await _context.ProductCategories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync(ct);
        var usedIds = input.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).ToHashSet();
        var items = await _context.InventoryItems.AsNoTracking().Include(i => i.Section)
            .Where(i => i.IsActive || usedIds.Contains(i.Id))
            .OrderBy(i => i.Section.SortOrder).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);
        var versions = input.Id is int pid
            ? await _context.RecipeVersions.AsNoTracking().Where(v => v.ProductId == pid).OrderByDescending(v => v.ChangedAt).ThenByDescending(v => v.Id).Take(15).ToListAsync(ct)
            : new List<RecipeVersion>();
        var names = await UserNamesAsync(versions.Select(v => v.UserId), ct);
        return new ProductEditViewModel
        {
            Input = input,
            IsActive = isActive,
            HasImage = hasImage,
            CanSeeCosts = canSeeCosts,
            Settings = await _metrics.SettingsAsync(ct),
            Saved = canSeeCosts ? saved : null,
            ErrorMessages = errors,
            Categories = categories.Where(c => c.IsActive || c.Id == input.CategoryId)
                .Select(c => new OptionItem(c.Id, MenuText.CategoryName(c))).ToList(),
            Items = items.Select(i => new EditorItem(i.Id, InventoryText.ItemName(i), i.ErpCode, i.UomText, i.RecipeUnit, MenuText.Unit(i.RecipeUnit),
                RecipeCosting.HasBridge(i.RecipeUnit, i.RecipeUnitsPerStockUnit) && i.IsActive,
                canSeeCosts ? RecipeCosting.CostPerRecipeUnit(i.CostPerStockUnit, i.RecipeUnitsPerStockUnit) : null,
                _links.GetPathByAction("Edit", "InventoryItems", new { id = i.Id }) ?? string.Empty)).ToList(),
            Versions = versions.Select(v => new RecipeVersionRow(v.ChangedAt, names.GetValueOrDefault(v.UserId, "—"), v.LineCount)).ToList()
        };
    }

    private async Task<Dictionary<string, string>> UserNamesAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var set = ids.Distinct().ToList();
        if (set.Count == 0) return new Dictionary<string, string>();
        return await _users.Users.AsNoTracking().Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    // ===================================================================== save

    public async Task<StockResult> SaveAsync(ClaimsPrincipal user, ProductInput input, IFormFile? image, CancellationToken ct)
    {
        Product? product = null;
        if (input.Id is int id)
        {
            product = await _context.Products.Include(p => p.Sizes).ThenInclude(s => s.Overrides).Include(p => p.RecipeLines)
                .AsSplitQuery().FirstOrDefaultAsync(p => p.Id == id, ct);
            if (product is null)
                return StockResult.NotFound();
        }

        var errors = new List<string>();
        var name = Clean(input.Name);
        var nameEn = NullIfEmpty(Clean(input.NameEn));
        var code = NullIfEmpty(Clean(input.Code));
        var description = NullIfEmpty(input.Description?.Trim());
        if (name.Length == 0) errors.Add(UiText.T("اسم المنتج مطلوب."));
        else if (name.Length > MenuRules.MaxNameLength) errors.Add(UiText.T("اسم المنتج أطول من {0} حرف.", MenuRules.MaxNameLength));
        if (nameEn?.Length > MenuRules.MaxNameLength) errors.Add(UiText.T("الاسم الإنجليزي أطول من {0} حرف.", MenuRules.MaxNameLength));
        if (code?.Length > MenuRules.MaxCodeLength) errors.Add(UiText.T("الكود أطول من {0} حرف.", MenuRules.MaxCodeLength));
        if (description?.Length > MenuRules.MaxDescriptionLength) errors.Add(UiText.T("الوصف أطول من {0} حرف.", MenuRules.MaxDescriptionLength));
        if (input.CategoryId is not int categoryId
            || !await _context.ProductCategories.AnyAsync(c => c.Id == categoryId && (c.IsActive || c.Id == (product == null ? 0 : product.CategoryId)), ct))
            errors.Add(UiText.T("اختار التصنيف."));
        if (code is not null && await _context.Products.AnyAsync(p => p.Code == code && p.Id != (input.Id ?? 0), ct))
            errors.Add(UiText.T("الكود «{0}» مستخدم لمنتج تاني.", code));

        // sizes — none = the implicit «عادي» (factor 1.000)
        var sizes = input.Sizes.Where(s => !(string.IsNullOrWhiteSpace(s.Name) && s.Factor is null && s.Price is null && s.Id is null)).ToList();
        var sizeIndexMap = new Dictionary<int, int>(); // posted index → index in `sizes`
        for (int i = 0, k = 0; i < input.Sizes.Count; i++)
            if (sizes.Contains(input.Sizes[i])) sizeIndexMap[i] = k++;
        if (sizes.Count == 0)
            sizes.Add(new ProductSizeInput { Name = "عادي", NameEn = "Regular", Factor = 1m, Price = 0m });
        if (sizes.Count > MenuRules.MaxSizes) errors.Add(UiText.T("أقصى عدد أحجام {0}.", MenuRules.MaxSizes));
        var sizeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sizes)
        {
            var sn = Clean(s.Name);
            if (sn.Length == 0) { errors.Add(UiText.T("اسم الحجم مطلوب.")); continue; }
            if (sn.Length > 50 || Clean(s.NameEn).Length > 50) errors.Add(UiText.T("اسم الحجم أطول من 50 حرف."));
            if (!sizeNames.Add(sn)) errors.Add(UiText.T("الحجم «{0}» مكرر.", sn));
            if (s.Factor is not decimal f || !MenuRules.IsValidFactor(f)) errors.Add(UiText.T("معامل الحجم «{0}» لازم يكون رقم أكبر من صفر (لحد 3 أرقام عشرية).", sn));
            if (s.Price is not decimal pr || !MenuRules.IsValidPrice(pr)) errors.Add(UiText.T("سعر الحجم «{0}» لازم يكون رقم موجب (لحد رقمين عشريين).", sn));
            if (s.Id is int sid && (product is null || product.Sizes.All(x => x.Id != sid))) return StockResult.NotFound();
        }

        // recipe lines
        var lines = input.Lines.Where(l => l.ItemId is not null).ToList();
        if (lines.Count > MenuRules.MaxRecipeLines) errors.Add(UiText.T("أقصى عدد مكونات {0}.", MenuRules.MaxRecipeLines));
        var itemIds = lines.Select(l => l.ItemId!.Value).ToList();
        var items = await _context.InventoryItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var seen = new HashSet<int>();
        foreach (var l in lines)
        {
            var iid = l.ItemId!.Value;
            if (!items.TryGetValue(iid, out var item)) { errors.Add(UiText.T("فيه مكوّن مش موجود في الأصناف.")); continue; }
            var label = InventoryText.ItemName(item);
            if (!seen.Add(iid)) errors.Add(UiText.T("المكوّن «{0}» متكرر — اكتبه مرة واحدة.", label));
            if (!item.IsActive) errors.Add(UiText.T("الصنف «{0}» متوقف — شيله من الوصفة.", label));
            else if (!RecipeCosting.HasBridge(item.RecipeUnit, item.RecipeUnitsPerStockUnit))
                errors.Add(UiText.T("«{0}»: أكمل بيانات الوحدة للصنف الأول (وحدة الوصفة وعددها في وحدة المخزن).", label));
            if (l.Quantity is not decimal q || !MenuRules.IsValidQuantity(q)) errors.Add(UiText.T("كمية «{0}» لازم تكون رقم أكبر من صفر (لحد 4 أرقام عشرية).", label));
            if (l.Note?.Trim().Length > MenuRules.MaxNoteLength) errors.Add(UiText.T("ملاحظة «{0}» أطول من {1} حرف.", label, MenuRules.MaxNoteLength));
        }

        // per-size overrides (only for items in the recipe; an empty quantity = no override)
        var overrides = new List<(int SizeIdx, int ItemId, decimal Qty)>();
        foreach (var o in input.Overrides.Where(o => o.Quantity is not null))
        {
            if (!sizeIndexMap.TryGetValue(o.SizeIndex, out var idx) || !seen.Contains(o.ItemId)) continue;
            if (!MenuRules.IsValidQuantity(o.Quantity!.Value))
            {
                errors.Add(UiText.T("الكمية المخصصة لحجم لازم تكون رقم أكبر من صفر (لحد 4 أرقام عشرية)."));
                continue;
            }
            if (overrides.Any(x => x.SizeIdx == idx && x.ItemId == o.ItemId)) continue;
            overrides.Add((idx, o.ItemId, o.Quantity.Value));
        }

        if (image is { Length: > 0 } && await _uploads.ValidateAsync(new[] { image }, StockRequestService.PhotoExtensions, UiText.T("صور بس (JPG / PNG / WEBP)")) is string bad)
            errors.Add(bad);

        if (errors.Count > 0)
            return StockResult.Invalid(errors.Distinct().ToList());

        // ── apply
        var userId = UserId(user);
        var now = DateTime.UtcNow;
        var isNew = product is null;
        if (product is null)
        {
            var maxOrder = await _context.Products.Where(p => p.CategoryId == input.CategoryId).Select(p => (int?)p.SortOrder).MaxAsync(ct) ?? 0;
            product = new Product { CreatedAt = now, CreatedBy = userId, SortOrder = maxOrder + 10 };
            _context.Products.Add(product);
        }
        else
        {
            product.UpdatedAt = now;
            product.UpdatedBy = userId;
        }
        product.Name = name;
        product.NameEn = nameEn;
        product.Code = code;
        product.Description = description;
        product.CategoryId = input.CategoryId!.Value;
        if (input.SortOrder is int so) product.SortOrder = so;

        if (image is { Length: > 0 })
        {
            var stored = (await _uploads.StoreFilesAsync(new[] { image }, ImageFolder, ct)).Single();
            product.ImageFile = stored.Key;
            product.ImageContentType = stored.ContentType;
        }
        else if (input.RemoveImage)
        {
            product.ImageFile = null; // the stored file stays (private storage; an old version may still be referenced by a copy)
            product.ImageContentType = null;
        }

        // sizes: update by id, add new, deactivate the rest
        var keptSizes = new List<ProductSize>();
        for (var i = 0; i < sizes.Count; i++)
        {
            var s = sizes[i];
            var size = s.Id is int sid ? product.Sizes.First(x => x.Id == sid) : null;
            if (size is null)
            {
                size = new ProductSize { CreatedAt = now, CreatedBy = userId };
                product.Sizes.Add(size);
            }
            else
            {
                size.UpdatedAt = now;
                size.UpdatedBy = userId;
            }
            size.Name = Clean(s.Name);
            size.NameEn = NullIfEmpty(Clean(s.NameEn));
            size.SizeFactor = s.Factor!.Value;
            size.BasePrice = s.Price!.Value;
            size.SortOrder = (i + 1) * 10;
            size.IsActive = true;
            keptSizes.Add(size);
        }
        foreach (var gone in product.Sizes.Where(x => !keptSizes.Contains(x) && x.IsActive))
        {
            gone.IsActive = false;
            gone.UpdatedAt = now;
            gone.UpdatedBy = userId;
        }

        // recipe lines: replace as a set (update in place by item, so ids stay stable)
        var byItem = product.RecipeLines.ToDictionary(l => l.ItemId);
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var iid = l.ItemId!.Value;
            if (!byItem.TryGetValue(iid, out var line))
            {
                line = new RecipeLine { ItemId = iid, CreatedAt = now, CreatedBy = userId };
                product.RecipeLines.Add(line);
            }
            else
            {
                line.UpdatedAt = now;
                line.UpdatedBy = userId;
            }
            line.Quantity = l.Quantity!.Value;
            line.ScalesWithSize = l.Scales;
            line.Note = NullIfEmpty(l.Note?.Trim());
            line.SortOrder = (i + 1) * 10;
        }
        foreach (var gone in product.RecipeLines.Where(x => !seen.Contains(x.ItemId)).ToList())
            _context.RecipeLines.Remove(gone);

        // overrides of the kept sizes: replace
        for (var i = 0; i < keptSizes.Count; i++)
        {
            var size = keptSizes[i];
            var wanted = overrides.Where(o => o.SizeIdx == i).ToDictionary(o => o.ItemId, o => o.Qty);
            foreach (var o in size.Overrides.ToList())
            {
                if (wanted.TryGetValue(o.ItemId, out var q)) { o.Quantity = q; wanted.Remove(o.ItemId); }
                else _context.ProductSizeRecipeOverrides.Remove(o);
            }
            foreach (var (iid, q) in wanted)
                size.Overrides.Add(new ProductSizeRecipeOverride { ItemId = iid, Quantity = q });
        }

        // RecipeVersion — only when the recipe differs from the last snapshot
        var snapshot = Snapshot(lines.Select((l, i) => (l.ItemId!.Value, l.Quantity!.Value, l.Scales, NullIfEmpty(l.Note?.Trim()))).ToList(),
            keptSizes.Select((s, i) => (s.Name, s.SizeFactor, overrides.Where(o => o.SizeIdx == i).OrderBy(o => o.ItemId).Select(o => (o.ItemId, o.Qty)).ToList())).ToList());
        var last = isNew ? null : await _context.RecipeVersions.AsNoTracking().Where(v => v.ProductId == product.Id)
            .OrderByDescending(v => v.ChangedAt).ThenByDescending(v => v.Id).Select(v => v.SnapshotJson).FirstOrDefaultAsync(ct);
        if (last != snapshot)
            _context.RecipeVersions.Add(new RecipeVersion { Product = product, ChangedAt = now, UserId = userId, SnapshotJson = snapshot, LineCount = lines.Count });

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return StockResult.Invalid(new List<string> { UiText.T("تعذّر الحفظ — الكود مستخدم أو المنتج اتعدّل من حساب تاني. حدّث الصفحة وجرّب تاني.") });
        }
        return StockResult.Done(product.Id, UiText.T("تم حفظ «{0}».", name));
    }

    /// <summary>The RecipeVersion JSON: lines in recipe order + sizes (name, factor, overrides). Stable for comparison.</summary>
    private static string Snapshot(List<(int ItemId, decimal Qty, bool Scales, string? Note)> lines,
        List<(string Name, decimal Factor, List<(int ItemId, decimal Qty)> Overrides)> sizes) =>
        JsonSerializer.Serialize(new
        {
            lines = lines.Select(l => new { itemId = l.ItemId, qty = l.Qty, scales = l.Scales, note = l.Note }),
            sizes = sizes.Select(s => new { name = s.Name, factor = s.Factor, overrides = s.Overrides.Select(o => new { itemId = o.ItemId, qty = o.Qty }) })
        });

    // ===================================================================== copy / on-off

    public async Task<StockResult> CopyAsync(ClaimsPrincipal user, int id, CancellationToken ct)
    {
        var src = await _context.Products.AsNoTracking().Include(p => p.Sizes).ThenInclude(s => s.Overrides).Include(p => p.RecipeLines)
            .AsSplitQuery().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (src is null)
            return StockResult.NotFound();
        var userId = UserId(user);
        var now = DateTime.UtcNow;
        var name = UiText.T("{0} (نسخة)", src.Name);
        if (name.Length > MenuRules.MaxNameLength) name = name[..MenuRules.MaxNameLength];
        var copy = new Product
        {
            Name = name, NameEn = src.NameEn is null ? null : (src.NameEn + " (copy)")[..Math.Min(MenuRules.MaxNameLength, src.NameEn.Length + 7)],
            Code = null, Description = src.Description, CategoryId = src.CategoryId, ImageFile = src.ImageFile, ImageContentType = src.ImageContentType,
            SortOrder = src.SortOrder + 1, IsActive = false, CreatedAt = now, CreatedBy = userId
        };
        var sizes = src.Sizes.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        foreach (var s in sizes)
            copy.Sizes.Add(new ProductSize
            {
                Name = s.Name, NameEn = s.NameEn, SizeFactor = s.SizeFactor, BasePrice = s.BasePrice, SortOrder = s.SortOrder, CreatedAt = now, CreatedBy = userId,
                Overrides = s.Overrides.Select(o => new ProductSizeRecipeOverride { ItemId = o.ItemId, Quantity = o.Quantity }).ToList()
            });
        var lines = src.RecipeLines.OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToList();
        foreach (var l in lines)
            copy.RecipeLines.Add(new RecipeLine { ItemId = l.ItemId, Quantity = l.Quantity, ScalesWithSize = l.ScalesWithSize, Note = l.Note, SortOrder = l.SortOrder, CreatedAt = now, CreatedBy = userId });
        _context.Products.Add(copy);
        _context.RecipeVersions.Add(new RecipeVersion
        {
            Product = copy, ChangedAt = now, UserId = userId, LineCount = lines.Count,
            SnapshotJson = Snapshot(lines.Select(l => (l.ItemId, l.Quantity, l.ScalesWithSize, l.Note)).ToList(),
                sizes.Select(s => (s.Name, s.SizeFactor, s.Overrides.OrderBy(o => o.ItemId).Select(o => (o.ItemId, o.Quantity)).ToList())).ToList())
        });
        await _context.SaveChangesAsync(ct);
        return StockResult.Done(copy.Id, UiText.T("اتعملت نسخة «{0}» — موقوفة لحد ما تراجعها وتفعّلها.", name));
    }

    public async Task<StockResult> ToggleActiveAsync(ClaimsPrincipal user, int id, CancellationToken ct)
    {
        var p = await _context.Products.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null)
            return StockResult.NotFound();
        p.IsActive = !p.IsActive; // soft only — recipe history and branch rows stay
        p.UpdatedAt = DateTime.UtcNow;
        p.UpdatedBy = UserId(user);
        await _context.SaveChangesAsync(ct);
        return StockResult.Done(p.Id, p.IsActive ? UiText.T("تم تفعيل المنتج — رجع في منيو كل الفروع.") : UiText.T("تم إيقاف المنتج — اختفى من منيو كل الفروع."));
    }

    private static string Clean(string? s) => string.Join(' ', (s ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;
}
