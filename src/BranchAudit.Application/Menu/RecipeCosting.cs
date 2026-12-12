namespace BranchAudit.Application.Menu;

/// <summary>2026-11-28: appsettings «Menu» (menu & recipes, inventory phase 3).</summary>
public class MenuOptions
{
    public const string SectionName = "Menu";

    /// <summary>true = ProductSize.BasePrice and branch prices INCLUDE VAT (the net price = price ÷ (1 + VAT)); false = they
    /// are net and VAT is added on top. The VAT rate is the company setting (MoneySettings), never hard-coded.</summary>
    public bool PricesIncludeVat { get; set; }

    /// <summary>A branch price further than ±this % from the HQ price asks for confirmation (never blocks).</summary>
    public decimal BranchPriceWarnPercent { get; set; } = 20m;

    /// <summary>Cost-of-price target shown on the menu («الهدف أقل من 35%»); at or under it = green.</summary>
    public decimal TargetCostPercent { get; set; } = 35m;

    /// <summary>Cost-of-price above this % = «تكلفة مرتفعة» (red).</summary>
    public decimal HighCostPercent { get; set; } = 45m;
}

/// <summary>What RecipeCosting needs to know about an inventory item.</summary>
public sealed record CostingItem(int ItemId, string Name, string? RecipeUnit, decimal? RecipeUnitsPerStockUnit, decimal? CostPerStockUnit, bool IsActive);

/// <summary>A recipe line as RecipeCosting sees it (base quantity for factor 1.000).</summary>
public sealed record CostingLine(int ItemId, decimal Quantity, bool ScalesWithSize);

/// <summary>One line of a size: its effective quantity, the cost per recipe unit (null = unknown) and the line cost.</summary>
public sealed record SizeLineCost(int ItemId, decimal Quantity, decimal? UnitCost, decimal? Cost, bool Overridden);

/// <summary>A size's cost. <see cref="Total"/> is null when any ingredient has no cost (or no bridge) — «غير مكتمل»,
/// never a partial number; <see cref="MissingItemIds"/> lists them.</summary>
public sealed record SizeCost(decimal? Total, IReadOnlyList<SizeLineCost> Lines, IReadOnlyList<int> MissingItemIds)
{
    public bool IsComplete => Total is not null;
    public bool HasRecipe => Lines.Count > 0;
}

/// <summary>
/// 2026-11-28: THE costing rule of the menu (one base recipe per product × the size factor). Every page, report and the
/// Excel go through here; wwwroot/js/recipe-editor.js only MIRRORS it for the live preview — keep the two in sync.
///   • cost per recipe unit = CostPerStockUnit ÷ RecipeUnitsPerStockUnit (null when either is missing / not positive);
///   • effective quantity for a size = the per-size override when there is one (it REPLACES the scaled quantity), else
///     Quantity × SizeFactor when the line scales, else Quantity;
///   • size cost = Σ effective quantity × cost per recipe unit — null («غير مكتمل») when ANY line has no cost;
///   • net price = price ÷ (1 + VAT%) when prices include VAT, else the price;
///   • margin = net price − cost; margin % = margin ÷ net price; cost % = cost ÷ net price (null when the price is 0).
/// No rounding here — pages format to 2 decimals.
/// </summary>
public static class RecipeCosting
{
    public static bool HasBridge(string? recipeUnit, decimal? unitsPerStockUnit) =>
        !string.IsNullOrWhiteSpace(recipeUnit) && unitsPerStockUnit is > 0m;

    public static bool HasBridge(CostingItem item) => HasBridge(item.RecipeUnit, item.RecipeUnitsPerStockUnit);

    /// <summary>Cost of one recipe unit, or null when the cost or the bridge is missing.</summary>
    public static decimal? CostPerRecipeUnit(decimal? costPerStockUnit, decimal? unitsPerStockUnit) =>
        costPerStockUnit is decimal c && c >= 0m && unitsPerStockUnit is decimal u && u > 0m ? c / u : null;

    public static decimal EffectiveQuantity(decimal quantity, bool scalesWithSize, decimal sizeFactor, decimal? overrideQuantity) =>
        overrideQuantity ?? (scalesWithSize ? quantity * sizeFactor : quantity);

    /// <param name="overrides">This size's overrides by item id (may be empty).</param>
    public static SizeCost CostForSize(IEnumerable<CostingLine> lines, IReadOnlyDictionary<int, CostingItem> items, decimal sizeFactor,
        IReadOnlyDictionary<int, decimal> overrides)
    {
        var result = new List<SizeLineCost>();
        var missing = new List<int>();
        decimal total = 0m;
        foreach (var line in lines)
        {
            var hasOverride = overrides.TryGetValue(line.ItemId, out var ov);
            var qty = EffectiveQuantity(line.Quantity, line.ScalesWithSize, sizeFactor, hasOverride ? ov : null);
            var unitCost = items.TryGetValue(line.ItemId, out var item) ? CostPerRecipeUnit(item.CostPerStockUnit, item.RecipeUnitsPerStockUnit) : null;
            decimal? cost = unitCost is decimal uc ? qty * uc : null;
            if (cost is decimal c) total += c;
            else missing.Add(line.ItemId);
            result.Add(new SizeLineCost(line.ItemId, qty, unitCost, cost, hasOverride));
        }
        return new SizeCost(missing.Count == 0 ? total : null, result, missing);
    }

    public static decimal NetPrice(decimal price, bool pricesIncludeVat, decimal vatPercent) =>
        pricesIncludeVat && vatPercent > 0m ? price / (1m + vatPercent / 100m) : price;

    public static decimal GrossPrice(decimal price, bool pricesIncludeVat, decimal vatPercent) =>
        pricesIncludeVat ? price : price * (1m + vatPercent / 100m);

    public static decimal? Margin(decimal netPrice, decimal? cost) => cost is decimal c ? netPrice - c : null;

    public static decimal? MarginPercent(decimal netPrice, decimal? cost) =>
        cost is decimal c && netPrice > 0m ? (netPrice - c) / netPrice * 100m : null;

    public static decimal? CostPercent(decimal netPrice, decimal? cost) =>
        cost is decimal c && netPrice > 0m ? c / netPrice * 100m : null;

    /// <summary>Percent difference of a branch price from the HQ price (null when the HQ price is 0).</summary>
    public static decimal? DeviationPercent(decimal hqPrice, decimal branchPrice) =>
        hqPrice > 0m ? (branchPrice - hqPrice) / hqPrice * 100m : null;

    /// <summary>true when the branch price is further than ±<paramref name="warnPercent"/> from the HQ price
    /// (any non-zero branch price when the HQ price is 0).</summary>
    public static bool IsOutsideWarnBand(decimal hqPrice, decimal branchPrice, decimal warnPercent) =>
        DeviationPercent(hqPrice, branchPrice) is decimal d ? Math.Abs(d) > warnPercent : branchPrice != hqPrice;
}

/// <summary>2026-11-28: validation limits and the recipe-unit list of the menu (one place).</summary>
public static class MenuRules
{
    public const int MaxRecipeLines = 40;
    public const int MaxSizes = 6;
    public const int MaxNameLength = 150;
    public const int MaxCodeLength = 30;
    public const int MaxDescriptionLength = 500;
    public const int MaxNoteLength = 200;
    public const decimal MaxSizeFactor = 99.999m;
    public const decimal MaxPrice = 99999999.99m;

    /// <summary>Recipe units an item may be bridged to (code → Arabic label). Codes match UomParser's BaseUnit where they exist.</summary>
    public static readonly IReadOnlyList<(string Code, string LabelAr)> RecipeUnits = new[]
    {
        ("g", "جم"), ("ml", "مل"), ("pcs", "قطعة"), ("pkt", "باكيت"), ("sheet", "ورقة"), ("roll", "رول")
    };

    public static bool IsRecipeUnit(string? code) => code is not null && RecipeUnits.Any(u => u.Code == code);

    /// <summary>A bridge SUGGESTION from the parsed UOM (never applied silently): kg → 1000 g, L → 1000 ml, else the parsed
    /// base unit × pack size when the unit is a recipe unit. Null when nothing can be suggested.</summary>
    public static (string Unit, decimal PerStockUnit)? SuggestBridge(decimal? packSize, string? baseUnit)
    {
        if (packSize is not decimal size || size <= 0m || string.IsNullOrEmpty(baseUnit))
            return null;
        return baseUnit switch
        {
            "kg" => ("g", size * 1000m),
            "L" => ("ml", size * 1000m),
            _ when IsRecipeUnit(baseUnit) => (baseUnit, size),
            _ => null
        };
    }

    public static bool IsValidQuantity(decimal q) => q > 0m && q <= 999999m && decimal.Round(q, 4) == q;
    public static bool IsValidFactor(decimal f) => f > 0m && f <= MaxSizeFactor && decimal.Round(f, 3) == f;
    public static bool IsValidPrice(decimal p) => p >= 0m && p <= MaxPrice && decimal.Round(p, 2) == p;
    public static bool IsValidCost(decimal c) => c >= 0m && c <= 99999999m && decimal.Round(c, 4) == c;
    public static bool IsValidUnitsPerStock(decimal u) => u > 0m && u <= 99999999m && decimal.Round(u, 4) == u;
}
