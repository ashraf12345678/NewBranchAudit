using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

// 2026-11-28: Menu & recipes («المنيو والوصفات»), inventory phase 3 — what the company SELLS (products, sizes, prices),
// what each product is MADE OF (one base recipe in inventory items × the size factor), what it COSTS (always computed
// live by Application/Menu/RecipeCosting from the items' current costs — no cost is stored on a recipe), and each
// branch's own menu (availability + price per size). Effective branch price / availability = Services/MenuQueries only.
// Soft delete only (IsActive) everywhere — old recipe versions and branch rows must still resolve their rows.
// NOT the coffee-calibration «CoffeeRecipe» (a different, unrelated feature).

/// <summary>A menu category («مشروبات ساخنة», «حلويات», …). Inactive = its products are hidden from every menu.</summary>
public class ProductCategory : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Product> Products { get; set; } = new List<Product>();
}

/// <summary>A product the company sells. <see cref="IsActive"/> = false hides it in EVERY branch (wins over a branch's
/// «متاح»). <see cref="ImageFile"/> = private storage key (served by MenuController.ProductImage), null = placeholder.</summary>
public class Product : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    /// <summary>Optional unique code (e.g. «LAT-01»).</summary>
    public string? Code { get; set; }
    public string? Description { get; set; }

    public int CategoryId { get; set; }
    public ProductCategory Category { get; set; } = null!;

    public string? ImageFile { get; set; }
    public string? ImageContentType { get; set; }

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<ProductSize> Sizes { get; set; } = new List<ProductSize>();
    public ICollection<RecipeLine> RecipeLines { get; set; } = new List<RecipeLine>();
}

/// <summary>A size of a product («صغير / وسط / كبير», or the single «عادي»). The base recipe is written for factor 1.000;
/// a size's quantity = base × <see cref="SizeFactor"/> for lines that scale. Soft delete (branch prices refer to it).</summary>
public class ProductSize : BaseEntity
{
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public decimal SizeFactor { get; set; } = 1m;
    /// <summary>HQ price (company currency; gross or net per Menu:PricesIncludeVat).</summary>
    public decimal BasePrice { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<ProductSizeRecipeOverride> Overrides { get; set; } = new List<ProductSizeRecipeOverride>();
}

/// <summary>One ingredient of a product's base recipe: <see cref="Quantity"/> in the item's RecipeUnit for factor 1.000.
/// Replaced as a set on every recipe save (the history lives in RecipeVersion).</summary>
public class RecipeLine : BaseEntity
{
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;

    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;

    public decimal Quantity { get; set; }
    /// <summary>true = quantity × size factor; false = the same for every size (a lid, a sugar sachet).</summary>
    public bool ScalesWithSize { get; set; } = true;
    public string? Note { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>The rare case the factor is not enough: for this size, this item uses <see cref="Quantity"/> instead of the
/// scaled base quantity (REPLACES it). Only for items that are in the product's recipe.</summary>
public class ProductSizeRecipeOverride
{
    public int Id { get; set; }
    public int SizeId { get; set; }
    public ProductSize Size { get; set; } = null!;
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;
    public decimal Quantity { get; set; }
}

/// <summary>A snapshot of a product's recipe (lines + size factors + overrides, JSON) written by every recipe save that
/// changed it — so phase 4 and audits can see what the recipe was on a date.</summary>
public class RecipeVersion
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public DateTime ChangedAt { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string SnapshotJson { get; set; } = string.Empty;
    public int LineCount { get; set; }
}

/// <summary>A branch's own setting for a product. No row = available at the HQ price.</summary>
public class MenuBranchProduct
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public int ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public bool IsAvailable { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>A branch's price for one size. No row / null = the HQ price.</summary>
public class MenuBranchProductSize
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public int SizeId { get; set; }
    public ProductSize Size { get; set; } = null!;
    public decimal? PriceOverride { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>One change of an item's cost per stock unit — written only by Services/ItemCostService (the item save path:
/// the item page and the import).</summary>
public class ItemCostHistory
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;
    public decimal? OldCost { get; set; }
    public decimal? NewCost { get; set; }
    public DateTime ChangedAt { get; set; }
    public string UserId { get; set; } = string.Empty;
}
