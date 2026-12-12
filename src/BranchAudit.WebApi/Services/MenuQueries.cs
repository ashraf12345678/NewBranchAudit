using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>A size as a branch sells it. <see cref="Price"/> = the branch price when set, else the HQ price.
/// <see cref="IsAvailable"/> = HQ-available (product + category + size active) AND the branch did not hide the product.</summary>
public sealed record EffectiveSize(int ProductId, int SizeId, decimal HqPrice, decimal? BranchPrice, bool HqAvailable, bool BranchAvailable)
{
    public decimal Price => BranchPrice ?? HqPrice;
    public bool IsAvailable => HqAvailable && BranchAvailable;
    public bool HasCustomPrice => BranchPrice is decimal b && b != HqPrice;
}

/// <summary>
/// 2026-11-28: THE effective price / availability of a product size in a branch (menu & recipes). Every page — and phase 4
/// later — reads it here; never recompute elsewhere. Rules:
///   • HQ availability = Product.IsActive AND its ProductCategory.IsActive AND ProductSize.IsActive — it always wins over a
///     branch's «متاح»;
///   • no MenuBranchProduct row = available; no MenuBranchProductSize row / null = the HQ price.
/// Callers scope the branch first (IOrgScopeService.ScopeAsync on ViewMenu / ManageBranchMenu).
/// </summary>
public static class MenuQueries
{
    /// <summary>Products a branch can offer at all (HQ-available, ignoring sizes).</summary>
    public static IQueryable<Product> HqAvailableProducts(IApplicationDbContext context) =>
        context.Products.Where(p => p.IsActive && p.Category.IsActive);

    public static bool IsHqAvailable(Product p, ProductCategory c, ProductSize s) => p.IsActive && c.IsActive && s.IsActive;

    public static EffectiveSize Resolve(Product p, ProductCategory c, ProductSize s, MenuBranchProduct? branchProduct, MenuBranchProductSize? branchSize) =>
        new(p.Id, s.Id, s.BasePrice, branchSize?.PriceOverride, IsHqAvailable(p, c, s), branchProduct?.IsAvailable ?? true);

    /// <summary>Every size of every product (active or not) as <paramref name="branchId"/> sells it, by size id.
    /// <paramref name="branchId"/> null = HQ (no branch rows).</summary>
    public static async Task<Dictionary<int, EffectiveSize>> ForBranchAsync(IApplicationDbContext context, int? branchId, CancellationToken ct)
    {
        var sizes = await context.ProductSizes.AsNoTracking().Include(s => s.Product).ThenInclude(p => p.Category).ToListAsync(ct);
        Dictionary<int, MenuBranchProduct> products = new();
        Dictionary<int, MenuBranchProductSize> prices = new();
        if (branchId is int b)
        {
            products = await context.MenuBranchProducts.AsNoTracking().Where(m => m.BranchId == b).ToDictionaryAsync(m => m.ProductId, ct);
            prices = await context.MenuBranchProductSizes.AsNoTracking().Where(m => m.BranchId == b).ToDictionaryAsync(m => m.SizeId, ct);
        }
        return sizes.ToDictionary(s => s.Id, s => Resolve(s.Product, s.Product.Category, s, products.GetValueOrDefault(s.ProductId), prices.GetValueOrDefault(s.Id)));
    }
}
