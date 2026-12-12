using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-11-28: Menu & recipes (inventory phase 3) — view models of «المنيو», «المنتجات والوصفات», the recipe editor,
// «تصنيفات المنيو», «منيو الفرع», «أسعار مختلفة عن الرئيس», «تكلفة المنتجات», «أين يُستخدم الصنف».

public sealed class MenuKpis
{
    public int Products { get; init; }
    public int Categories { get; init; }
    public decimal? AverageCostPercent { get; init; }
    public int WithoutRecipe { get; init; }
    public int Incomplete { get; init; }
    public int HighCost { get; init; }
    public List<string> HighCostNames { get; init; } = new();
}

// ───────────────────────────── «المنيو» (HQ menu, mockup 4)

public sealed record MenuCategoryChip(int Id, string Name, int Count);

public sealed class MenuCardSize
{
    public string Name { get; init; } = string.Empty;
    public decimal Price { get; init; }
    public bool CustomPrice { get; init; }
    public bool IsBase { get; init; }
}

public sealed class MenuCard
{
    public ProductCostInfo Product { get; init; } = null!;
    public List<MenuCardSize> Sizes { get; init; } = new();
    /// <summary>false = hidden in the selected branch (or off at HQ).</summary>
    public bool Available { get; init; } = true;
    public string CostTone { get; init; } = "muted";
}

public sealed class MenuIndexViewModel
{
    public string? Q { get; set; }
    public int? CategoryId { get; set; }
    /// <summary>active (default) / inactive / all.</summary>
    public string Status { get; set; } = "active";
    public int? BranchId { get; set; }
    public string? BranchName { get; set; }
    public List<OptionItem> Branches { get; set; } = new();
    public bool CanSeeCosts { get; set; }
    public bool CanManage { get; set; }
    public MenuSettings Settings { get; set; } = null!;
    public MenuKpis Kpis { get; set; } = new();
    public int AllCount { get; set; }
    public List<MenuCategoryChip> Chips { get; set; } = new();
    public List<MenuCard> Cards { get; set; } = new();
}

// ───────────────────────────── «المنتجات والوصفات» (list)

public sealed class ProductsIndexViewModel
{
    public string Status { get; set; } = "active";
    public bool CanSeeCosts { get; set; }
    public MenuSettings Settings { get; set; } = null!;
    public List<ProductCostInfo> Products { get; set; } = new();
}

// ───────────────────────────── the recipe editor (mockup 3)

public class ProductInput
{
    public int? Id { get; set; }
    public string? Name { get; set; }
    public string? NameEn { get; set; }
    public string? Code { get; set; }
    public string? Description { get; set; }
    public int? CategoryId { get; set; }
    public int? SortOrder { get; set; }
    public bool RemoveImage { get; set; }
    public List<ProductSizeInput> Sizes { get; set; } = new();
    public List<RecipeLineInput> Lines { get; set; } = new();
    public List<RecipeOverrideInput> Overrides { get; set; } = new();
}

public class ProductSizeInput
{
    public int? Id { get; set; }
    public string? Name { get; set; }
    public string? NameEn { get; set; }
    public decimal? Factor { get; set; }
    public decimal? Price { get; set; }
}

public class RecipeLineInput
{
    public int? ItemId { get; set; }
    public decimal? Quantity { get; set; }
    public bool Scales { get; set; } = true;
    public string? Note { get; set; }
}

/// <summary>A per-size quantity that REPLACES the scaled one. <see cref="SizeIndex"/> = the size's row index in the form
/// (new sizes have no id yet).</summary>
public class RecipeOverrideInput
{
    public int SizeIndex { get; set; }
    public int ItemId { get; set; }
    public decimal? Quantity { get; set; }
}

/// <summary>An inventory item as the editor's search offers it. <see cref="UnitCost"/> only for cost viewers.</summary>
public sealed record EditorItem(int Id, string Name, string? Erp, string Uom, string? Unit, string UnitLabel, bool Bridged, decimal? UnitCost, string EditUrl);

public sealed record RecipeVersionRow(DateTime ChangedAt, string UserName, int LineCount);

public sealed class ProductEditViewModel
{
    public ProductInput Input { get; set; } = new();
    public bool IsNew => Input.Id is null;
    public bool IsActive { get; set; } = true;
    public bool HasImage { get; set; }
    public List<OptionItem> Categories { get; set; } = new();
    public List<EditorItem> Items { get; set; } = new();
    public bool CanSeeCosts { get; set; }
    public MenuSettings Settings { get; set; } = null!;
    /// <summary>The saved product's costs (server-side numbers for the first render; the JS keeps them live).</summary>
    public ProductCostInfo? Saved { get; set; }
    public List<RecipeVersionRow> Versions { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

// ───────────────────────────── «تصنيفات المنيو»

public sealed record ProductCategoryRow(int Id, string Name, string? NameEn, int SortOrder, bool IsActive, int ProductCount);

public sealed class ProductCategoriesViewModel
{
    public List<ProductCategoryRow> Categories { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

// ───────────────────────────── «منيو الفرع» (mockup 5)

public sealed class BranchMenuSizeRow
{
    public int SizeId { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal HqPrice { get; init; }
    public decimal? BranchPrice { get; set; }
    /// <summary>What the input shows (the typed text after an error / confirmation).</summary>
    public string InputText { get; set; } = string.Empty;
    public decimal? Cost { get; init; }
    public bool OutsideBand { get; set; }
}

public sealed class BranchMenuRow
{
    public int ProductId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public bool Available { get; set; }
    public List<BranchMenuSizeRow> Sizes { get; init; } = new();
    public bool HasCustomPrice => Sizes.Any(s => s.BranchPrice is decimal b && b != s.HqPrice);
}

public sealed class BranchMenuViewModel
{
    public List<OptionItem> Branches { get; set; } = new();
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    /// <summary>all / available / hidden / custom.</summary>
    public string Filter { get; set; } = "all";
    public bool CanSeeCosts { get; set; }
    public bool CanSeeDeviations { get; set; }
    public MenuSettings Settings { get; set; } = null!;
    public List<BranchMenuRow> Rows { get; set; } = new();
    public int Total => Rows.Count;
    public int Available => Rows.Count(r => r.Available);
    public int Hidden => Rows.Count(r => !r.Available);
    public int CustomPriced => Rows.Count(r => r.HasCustomPrice);
    /// <summary>Non-empty = the save stopped to ask: these prices are outside ±X% of the HQ price.</summary>
    public List<string> PendingConfirm { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>The posted branch menu: every product on the page, the ones ticked «يُباع», and the price per size id
/// (empty = the HQ price).</summary>
public class BranchMenuInput
{
    public int BranchId { get; set; }
    public List<int> Products { get; set; } = new();
    public List<int> Available { get; set; } = new();
    public Dictionary<int, string?> Price { get; set; } = new();
    public bool ConfirmDeviation { get; set; }
}

public sealed record PriceDeviationRow(int BranchId, string Branch, int ProductId, string Product, string Size, decimal HqPrice, decimal BranchPrice,
    decimal? DeviationPercent, bool OutsideBand);

public sealed record HiddenCountRow(int BranchId, string Branch, int Hidden);

public sealed class PriceDeviationsViewModel
{
    public MenuSettings Settings { get; set; } = null!;
    public List<PriceDeviationRow> Rows { get; set; } = new();
    public List<HiddenCountRow> Hidden { get; set; } = new();
    public int BranchCount { get; set; }
}

// ───────────────────────────── «تكلفة المنتجات» + «أين يُستخدم الصنف»

public sealed class CostReportFilter
{
    public int? CategoryId { get; set; }
    /// <summary>Only sizes whose margin % is under this.</summary>
    public decimal? UnderMargin { get; set; }
    public bool IncludeInactive { get; set; }
}

public sealed class CostReportRow
{
    public int ProductId { get; init; }
    public string Product { get; init; } = string.Empty;
    public string? Code { get; init; }
    public string Category { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public string Size { get; init; } = string.Empty;
    public decimal Factor { get; init; }
    public decimal Price { get; init; }
    public decimal NetPrice { get; init; }
    public decimal? Cost { get; init; }
    public decimal? Margin { get; init; }
    public decimal? MarginPercent { get; init; }
    public decimal? CostPercent { get; init; }
    public string Tone { get; init; } = "muted";
}

public sealed record IncompleteProductRow(int ProductId, string Name, string Category, List<string> MissingItems);

public sealed class CostReportViewModel
{
    public CostReportFilter Filter { get; set; } = new();
    public MenuSettings Settings { get; set; } = null!;
    public List<OptionItem> Categories { get; set; } = new();
    public List<CostReportRow> Rows { get; set; } = new();
    public List<IncompleteProductRow> Incomplete { get; set; } = new();
    public List<IncompleteProductRow> WithoutRecipe { get; set; } = new();
}

public sealed class ItemUsageRow
{
    public int ProductId { get; init; }
    public string Product { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public string Size { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public bool Overridden { get; init; }
    public decimal? ItemCost { get; init; }
    public decimal? SizeCost { get; init; }
    public decimal Price { get; init; }
    public decimal? CostPercent { get; init; }
    public string Tone { get; init; } = "muted";
}

public sealed record ItemCostHistoryRow(DateTime ChangedAt, decimal? OldCost, decimal? NewCost, string UserId)
{
    public string UserName { get; set; } = string.Empty;
}

public sealed class ItemUsageViewModel
{
    public int ItemId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? ErpCode { get; init; }
    public string UomText { get; init; } = string.Empty;
    public string? RecipeUnit { get; init; }
    public decimal? UnitsPerStockUnit { get; init; }
    public decimal? CostPerStockUnit { get; init; }
    public decimal? CostPerRecipeUnit { get; init; }
    public DateTime? CostChangedAt { get; init; }
    public MenuSettings Settings { get; init; } = null!;
    public int ProductCount { get; init; }
    public List<ItemUsageRow> Rows { get; init; } = new();
    public List<ItemCostHistoryRow> History { get; init; } = new();
}
