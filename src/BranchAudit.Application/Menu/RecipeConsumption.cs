using System.Text.Json;

namespace BranchAudit.Application.Menu;

/// <summary>A size of a recipe snapshot (RecipeVersion.SnapshotJson): its name, factor and per-size overrides by item.</summary>
public sealed record RecipeSnapshotSize(string Name, decimal Factor, IReadOnlyDictionary<int, decimal> Overrides);

/// <summary>A recipe as it was at a moment (a RecipeVersion, or the current recipe when there is none).</summary>
public sealed record RecipeSnapshot(IReadOnlyList<CostingLine> Lines, IReadOnlyList<RecipeSnapshotSize> Sizes);

/// <summary>Sold quantity of one product size, with the recipe that applies to it.</summary>
/// <param name="Recipe">Null = the product has no recipe at all (nothing is consumed; it is a direct sale).</param>
/// <param name="UsedCurrentRecipe">true = no RecipeVersion existed at sale time, so the CURRENT recipe was used (flagged).</param>
public sealed record ConsumptionSale(int ProductId, string ProductName, string SizeName, decimal SizeFactor, int Quantity,
    RecipeSnapshot? Recipe, bool UsedCurrentRecipe);

/// <summary>Which product produced part of an item's quantity («التفصيل»).</summary>
public sealed record ConsumptionSource(int ProductId, string ProductName, string SizeName, int Quantity, decimal RecipeQuantity, bool UsedCurrentRecipe);

/// <summary>
/// One ingredient of the day. <see cref="StockQuantity"/> = the quantity in the item's STOCK unit (3 decimals) — null =
/// «غير محسوب» (no confirmed unit bridge, or the item is inactive / unknown): it is reported, never silently skipped.
/// </summary>
public sealed record ConsumptionItem(int ItemId, decimal RecipeQuantity, decimal? StockQuantity, string? Problem,
    IReadOnlyList<ConsumptionSource> Sources)
{
    public bool IsComputed => StockQuantity is not null;
    public bool UsedCurrentRecipe => Sources.Any(s => s.UsedCurrentRecipe);
}

/// <summary>
/// 2026-12-01: THE ingredient-consumption rule of recipe-based sales (inventory phase 4) — one place; pure.
///   For each sold line: effective quantity per recipe line = <see cref="RecipeCosting.EffectiveQuantity"/> (base × the
///   size factor when the line scales; a per-size override REPLACES it) × the sold quantity (negative on refund orders).
///   The size is found by NAME in the recipe snapshot (a size rename writes a new RecipeVersion, so the version of the sale
///   has the name of the sale); not found → the line's own factor snapshot, without overrides.
///   Σ per item in RECIPE units → STOCK units = Σ ÷ RecipeUnitsPerStockUnit, rounded to 3 decimals (half away from zero)
///   on the item total. An item without a confirmed bridge or inactive → «غير محسوب» (StockQuantity null) with the products
///   that need it.
/// Callers: Services/RecipeConsumptionService (reads the POS lines through IPosConsumptionSource) → the «جرد اليوم» column
/// «مبيعات الوصفات» (live while Open, frozen at close) and the close posting (one BranchSale movement per item).
/// </summary>
public static class RecipeConsumption
{
    public const string ProblemNoBridge = "NoBridge";
    public const string ProblemInactive = "Inactive";
    public const string ProblemUnknown = "Unknown";

    public static IReadOnlyList<ConsumptionItem> Compute(IEnumerable<ConsumptionSale> sales, IReadOnlyDictionary<int, CostingItem> items)
    {
        var totals = new Dictionary<int, decimal>();
        var sources = new Dictionary<int, Dictionary<(int ProductId, string Size, bool Current), (string Name, int Qty, decimal RecipeQty)>>();
        foreach (var sale in sales)
        {
            if (sale.Recipe is null || sale.Quantity == 0)
                continue;
            var size = sale.Recipe.Sizes.FirstOrDefault(s => string.Equals(s.Name, sale.SizeName, StringComparison.Ordinal));
            var factor = size?.Factor ?? sale.SizeFactor;
            var overrides = size?.Overrides ?? new Dictionary<int, decimal>();
            foreach (var line in sale.Recipe.Lines)
            {
                var perUnit = RecipeCosting.EffectiveQuantity(line.Quantity, line.ScalesWithSize, factor,
                    overrides.TryGetValue(line.ItemId, out var ov) ? ov : null);
                var qty = perUnit * sale.Quantity;
                totals[line.ItemId] = totals.GetValueOrDefault(line.ItemId) + qty;
                if (!sources.TryGetValue(line.ItemId, out var bySource))
                    sources[line.ItemId] = bySource = new();
                var key = (sale.ProductId, sale.SizeName, sale.UsedCurrentRecipe);
                var cur = bySource.GetValueOrDefault(key, (sale.ProductName, 0, 0m));
                bySource[key] = (sale.ProductName, cur.Item2 + sale.Quantity, cur.Item3 + qty);
            }
        }

        var result = new List<ConsumptionItem>();
        foreach (var (itemId, recipeQty) in totals.OrderBy(t => t.Key))
        {
            items.TryGetValue(itemId, out var item);
            string? problem = item is null ? ProblemUnknown
                : !item.IsActive ? ProblemInactive
                : !RecipeCosting.HasBridge(item) ? ProblemNoBridge
                : null;
            decimal? stock = problem is null ? ToStockUnits(recipeQty, item!.RecipeUnitsPerStockUnit!.Value) : null;
            var list = sources[itemId]
                .Select(s => new ConsumptionSource(s.Key.ProductId, s.Value.Name, s.Key.Size, s.Value.Qty, s.Value.RecipeQty, s.Key.Current))
                .OrderBy(s => s.ProductName, StringComparer.Ordinal).ThenBy(s => s.SizeName, StringComparer.Ordinal).ToList();
            result.Add(new ConsumptionItem(itemId, recipeQty, stock, problem, list));
        }
        return result;
    }

    /// <summary>Recipe units → stock units (3 decimals, half away from zero).</summary>
    public static decimal ToStockUnits(decimal recipeQuantity, decimal recipeUnitsPerStockUnit) =>
        Math.Round(recipeQuantity / recipeUnitsPerStockUnit, 3, MidpointRounding.AwayFromZero);

    /// <summary>Reads a RecipeVersion.SnapshotJson (ProductService.Snapshot: lines {itemId, qty, scales, note} + sizes
    /// {name, factor, overrides [{itemId, qty}]}). Null when the JSON can't be read.</summary>
    public static RecipeSnapshot? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var lines = new List<CostingLine>();
            if (root.TryGetProperty("lines", out var ls) && ls.ValueKind == JsonValueKind.Array)
                foreach (var l in ls.EnumerateArray())
                    lines.Add(new CostingLine(l.GetProperty("itemId").GetInt32(), l.GetProperty("qty").GetDecimal(),
                        !l.TryGetProperty("scales", out var sc) || sc.ValueKind != JsonValueKind.False));
            var sizes = new List<RecipeSnapshotSize>();
            if (root.TryGetProperty("sizes", out var ss) && ss.ValueKind == JsonValueKind.Array)
                foreach (var s in ss.EnumerateArray())
                {
                    var ov = new Dictionary<int, decimal>();
                    if (s.TryGetProperty("overrides", out var os) && os.ValueKind == JsonValueKind.Array)
                        foreach (var o in os.EnumerateArray())
                            ov[o.GetProperty("itemId").GetInt32()] = o.GetProperty("qty").GetDecimal();
                    sizes.Add(new RecipeSnapshotSize(s.GetProperty("name").GetString() ?? string.Empty, s.GetProperty("factor").GetDecimal(), ov));
                }
            return new RecipeSnapshot(lines, sizes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return null;
        }
    }
}
