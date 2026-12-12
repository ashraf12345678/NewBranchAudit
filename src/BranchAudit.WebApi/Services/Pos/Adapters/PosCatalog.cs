using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Pos.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services.Pos.Adapters;

/// <summary>
/// 2026-12-01: POS → Menu adapter (IPosCatalog). The ONLY place the POS reads the menu. Price / availability = THE rule
/// of Services/MenuQueries (never recomputed here): HQ availability (product + category + size active) AND the branch did
/// not hide the product; price = the branch price when set, else the HQ price. On extraction this becomes an API client.
/// </summary>
public class PosCatalog : IPosCatalog
{
    private readonly IApplicationDbContext _context;
    private readonly IFileStorageService _storage;

    public PosCatalog(IApplicationDbContext context, IFileStorageService storage)
    {
        _context = context;
        _storage = storage;
    }

    public async Task<PosCatalogData> ForBranchAsync(int branchId, CancellationToken ct)
    {
        var effective = await MenuQueries.ForBranchAsync(_context, branchId, ct);
        var categories = await _context.ProductCategories.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Id)
            .Select(c => new PosCatalogCategory(c.Id, c.Name, c.NameEn, c.SortOrder)).ToListAsync(ct);
        var products = await MenuQueries.HqAvailableProducts(_context).AsNoTracking()
            .Include(p => p.Sizes.Where(s => s.IsActive))
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .ToListAsync(ct);
        var list = products
            .Select(p => new PosCatalogProduct(p.Id, p.CategoryId, p.Name, p.NameEn, p.ImageFile is not null, p.SortOrder,
                p.Sizes.OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
                    .Select(s => ToSellable(p.Id, p.Name, p.NameEn, s.Id, s.Name, s.NameEn, s.SizeFactor, s.SortOrder, effective.GetValueOrDefault(s.Id)))
                    .ToList()))
            .Where(p => p.Sizes.Count > 0)
            .ToList();
        return new PosCatalogData(categories, list);
    }

    public async Task<Dictionary<int, PosSellableSize>> SizesAsync(int branchId, IReadOnlyCollection<int> sizeIds, CancellationToken ct)
    {
        if (sizeIds.Count == 0)
            return new();
        var effective = await MenuQueries.ForBranchAsync(_context, branchId, ct);
        var sizes = await _context.ProductSizes.AsNoTracking().Include(s => s.Product)
            .Where(s => sizeIds.Contains(s.Id)).ToListAsync(ct);
        return sizes.ToDictionary(s => s.Id, s => ToSellable(s.ProductId, s.Product.Name, s.Product.NameEn, s.Id, s.Name, s.NameEn,
            s.SizeFactor, s.SortOrder, effective.GetValueOrDefault(s.Id)));
    }

    public async Task<Dictionary<int, int>> RecipeVersionsAsync(IReadOnlyCollection<int> productIds, DateTime atUtc, CancellationToken ct)
    {
        if (productIds.Count == 0)
            return new();
        var rows = await _context.RecipeVersions.AsNoTracking()
            .Where(v => productIds.Contains(v.ProductId) && v.ChangedAt <= atUtc)
            .Select(v => new { v.ProductId, v.Id, v.ChangedAt }).ToListAsync(ct);
        return rows.GroupBy(r => r.ProductId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ChangedAt).ThenByDescending(r => r.Id).First().Id);
    }

    /// <summary>The product photo for the cashier screen (private storage key of the menu) — path + content type, or null.</summary>
    public async Task<(string Path, string ContentType)?> ProductImageAsync(int productId, CancellationToken ct)
    {
        var p = await _context.Products.AsNoTracking().Where(x => x.Id == productId && x.IsActive)
            .Select(x => new { x.ImageFile, x.ImageContentType }).FirstOrDefaultAsync(ct);
        if (p?.ImageFile is null)
            return null;
        var path = _storage.GetPrivateFilePath(p.ImageFile);
        return path is null ? null : (path, p.ImageContentType ?? "image/jpeg");
    }

    private static PosSellableSize ToSellable(int productId, string productName, string? productNameEn, int sizeId, string sizeName,
        string? sizeNameEn, decimal factor, int sort, EffectiveSize? e) =>
        new(productId, sizeId, productName, productNameEn, sizeName, sizeNameEn, factor, e?.Price ?? 0m, e?.IsAvailable ?? false, sort);
}

/// <summary>2026-12-01: «يستخدم نقطة البيع» per branch (PosBranchSettings; no row = OFF).</summary>
public class PosBranchSwitch : IPosBranchSwitch
{
    private readonly IApplicationDbContext _context;

    public PosBranchSwitch(IApplicationDbContext context)
    {
        _context = context;
    }

    public Task<bool> UsesPosAsync(int branchId, CancellationToken ct = default) =>
        _context.PosBranchSettings.AsNoTracking().AnyAsync(s => s.BranchId == branchId && s.UsesPos, ct);

    public async Task<HashSet<int>> PosBranchIdsAsync(CancellationToken ct = default) =>
        (await _context.PosBranchSettings.AsNoTracking().Where(s => s.UsesPos).Select(s => s.BranchId).ToListAsync(ct)).ToHashSet();

    public async Task<(string Name, string? NameEn, string? City)?> BranchAsync(int branchId, CancellationToken ct = default)
    {
        var b = await _context.Branches.AsNoTracking().Where(x => x.Id == branchId).Select(x => new { x.Name, x.NameEn, x.City }).FirstOrDefaultAsync(ct);
        return b is null ? null : (b.Name, b.NameEn, b.City);
    }
}
