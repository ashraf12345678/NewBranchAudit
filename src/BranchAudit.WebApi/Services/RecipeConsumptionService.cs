using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Menu;
using BranchAudit.Application.Pos.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>The recipe consumption of a set of POS lines: per item (with the breakdown) + how many paid lines were read.</summary>
public sealed record DayConsumption(IReadOnlyList<ConsumptionItem> Items, int SoldLines, int LinesWithoutRecipe)
{
    public static DayConsumption Empty { get; } = new(Array.Empty<ConsumptionItem>(), 0, 0);

    /// <summary>Stock-unit quantity per computed item («مبيعات الوصفات»).</summary>
    public Dictionary<int, decimal> StockByItem() => Items.Where(i => i.IsComputed).ToDictionary(i => i.ItemId, i => i.StockQuantity!.Value);

    public IEnumerable<ConsumptionItem> NotComputed => Items.Where(i => !i.IsComputed);
}

public interface IRecipeConsumptionService
{
    /// <summary>
    /// The live consumption of an OPEN inventory day: the POS orders not yet consumed with BusinessDate = the day — plus the
    /// late orders of already-closed days when every earlier day is closed (then this is the day that will consume them).
    /// </summary>
    Task<DayConsumption> ForOpenDayAsync(int branchId, DateOnly day, CancellationToken ct);

    /// <summary>What the close of <paramref name="day"/> consumes: every not-yet-consumed paid order with BusinessDate ≤ day
    /// (days close in date order). Call inside the close transaction.</summary>
    Task<DayConsumption> ForCloseAsync(int branchId, DateOnly day, CancellationToken ct);

    /// <summary>The breakdown of a closed day (the orders it claimed).</summary>
    Task<DayConsumption> ForClosedDayAsync(int inventoryDayId, CancellationToken ct);
}

/// <summary>
/// 2026-12-01 (inventory phase 4): reads the sold lines ONLY through IPosConsumptionSource (never the Pos tables), resolves
/// the recipe of each line — the RecipeVersion stored on the line at sale time; none → the CURRENT recipe, flagged — and
/// hands everything to THE rule, Application/Menu/RecipeConsumption.
/// </summary>
public class RecipeConsumptionService : IRecipeConsumptionService
{
    private readonly IApplicationDbContext _context;
    private readonly IPosConsumptionSource _pos;
    private readonly Microsoft.Extensions.Options.IOptions<BranchAudit.Application.Sales.SalesOptions> _sales;

    public RecipeConsumptionService(IApplicationDbContext context, IPosConsumptionSource pos,
        Microsoft.Extensions.Options.IOptions<BranchAudit.Application.Sales.SalesOptions> sales)
    {
        _context = context;
        _pos = pos;
        _sales = sales;
    }

    public async Task<DayConsumption> ForOpenDayAsync(int branchId, DateOnly day, CancellationToken ct)
    {
        var firstOpen = await BranchInventoryQueries.FirstOpenDayAsync(_context, branchId, day, ct);
        DateOnly? from = firstOpen is null || firstOpen.Value >= day ? null : day;
        return await FromLinesAsync(await _pos.UnclaimedAsync(branchId, from, day, ct), ct);
    }

    public async Task<DayConsumption> ForCloseAsync(int branchId, DateOnly day, CancellationToken ct) =>
        await FromLinesAsync(await _pos.UnclaimedAsync(branchId, null, day, ct), ct);

    public async Task<DayConsumption> ForClosedDayAsync(int inventoryDayId, CancellationToken ct) =>
        await FromLinesAsync(await _pos.ClaimedByAsync(inventoryDayId, ct), ct);

    private async Task<DayConsumption> FromLinesAsync(List<PosSoldLine> lines, CancellationToken ct)
    {
        if (lines.Count == 0)
            return DayConsumption.Empty;

        // recipes stored on the lines (RecipeVersion at sale time)
        var versionIds = lines.Where(l => l.RecipeVersionId is not null).Select(l => l.RecipeVersionId!.Value).Distinct().ToList();
        var versions = (await _context.RecipeVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id))
                .Select(v => new { v.Id, v.SnapshotJson }).ToListAsync(ct))
            .ToDictionary(v => v.Id, v => RecipeConsumption.Parse(v.SnapshotJson));

        // the CURRENT recipe for lines sold before any version existed (flagged)
        var currentIds = lines.Where(l => l.RecipeVersionId is null || versions.GetValueOrDefault(l.RecipeVersionId.Value) is null)
            .Select(l => l.ProductId).Distinct().ToList();
        var current = new Dictionary<int, RecipeSnapshot?>();
        if (currentIds.Count > 0)
        {
            var products = await _context.Products.AsNoTracking().Where(p => currentIds.Contains(p.Id))
                .Include(p => p.RecipeLines).Include(p => p.Sizes).ThenInclude(s => s.Overrides).AsSplitQuery().ToListAsync(ct);
            foreach (var p in products)
                current[p.Id] = p.RecipeLines.Count == 0 ? null : new RecipeSnapshot(
                    p.RecipeLines.OrderBy(l => l.SortOrder).Select(l => new CostingLine(l.ItemId, l.Quantity, l.ScalesWithSize)).ToList(),
                    p.Sizes.Select(s => new RecipeSnapshotSize(s.Name, s.SizeFactor, s.Overrides.ToDictionary(o => o.ItemId, o => o.Quantity))).ToList());
        }

        var sales = new List<ConsumptionSale>();
        var withoutRecipe = 0;
        foreach (var l in lines)
        {
            var stored = l.RecipeVersionId is int vid ? versions.GetValueOrDefault(vid) : null;
            var recipe = stored ?? current.GetValueOrDefault(l.ProductId);
            if (recipe is null || recipe.Lines.Count == 0)
                withoutRecipe++;
            sales.Add(new ConsumptionSale(l.ProductId, l.ProductName, l.SizeName, l.SizeFactor, l.Quantity, recipe, stored is null && recipe is not null));
        }

        var itemIds = sales.Where(s => s.Recipe is not null).SelectMany(s => s.Recipe!.Lines.Select(x => x.ItemId)).Distinct().ToList();
        var items = await _context.InventoryItems.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new CostingItem(i.Id, i.Name, i.RecipeUnit, i.RecipeUnitsPerStockUnit, i.CostPerStockUnit, i.IsActive))
            .ToDictionaryAsync(i => i.ItemId, ct);
        return new DayConsumption(RecipeConsumption.Compute(sales, items), lines.Count, withoutRecipe);
    }
}
