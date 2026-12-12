using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Menu;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services;

/// <summary>A size with its live cost (RecipeCosting) against its HQ price.</summary>
public sealed class SizeCostInfo
{
    public int SizeId { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Factor { get; init; }
    public decimal Price { get; init; }
    public decimal NetPrice { get; init; }
    public SizeCost Cost { get; init; } = null!;
    public decimal? CostPercent { get; init; }
    public decimal? Margin { get; init; }
    public decimal? MarginPercent { get; init; }
    public bool IsBase { get; set; }
}

/// <summary>A product with every ACTIVE size costed.</summary>
public sealed class ProductCostInfo
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Code { get; init; }
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public int CategorySort { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public bool CategoryActive { get; init; }
    public bool HasImage { get; init; }
    public int LineCount { get; init; }
    public List<SizeCostInfo> Sizes { get; init; } = new();
    /// <summary>Names of the ingredients with no cost (or no unit bridge any more) — «غير مكتمل».</summary>
    public List<string> MissingItems { get; init; } = new();
    public SizeCostInfo? Base => Sizes.FirstOrDefault(s => s.IsBase) ?? Sizes.FirstOrDefault();
    public bool HasRecipe => LineCount > 0;
    public bool IsComplete => HasRecipe && MissingItems.Count == 0;
    public bool IsOnMenu => IsActive && CategoryActive;
}

public sealed record MenuSettings(MenuOptions Options, MoneySettings Money);

public interface IMenuMetricsService
{
    Task<MenuSettings> SettingsAsync(CancellationToken ct);

    /// <summary>Every product (active or not) with its active sizes costed live.</summary>
    Task<List<ProductCostInfo>> ProductsAsync(CancellationToken ct);

    /// <summary>Costs of one product's sizes from typed (unsaved) data — used to re-render the editor after an error.</summary>
    Task<Dictionary<int, CostingItem>> CostingItemsAsync(CancellationToken ct);

    /// <summary>The menu KPIs (mockup 4) over the products on the menu.</summary>
    MenuKpis Kpis(IReadOnlyList<ProductCostInfo> products, MenuOptions options);

    /// <summary>«تكلفة المنتجات»: product × size rows (sorted by cost % desc), filtered, + the incomplete list.</summary>
    Task<CostReportViewModel> CostReportAsync(CostReportFilter filter, CancellationToken ct);

    /// <summary>«أين يُستخدم الصنف».</summary>
    Task<ItemUsageViewModel?> ItemUsageAsync(int itemId, CancellationToken ct);

    byte[] CostExcel(CostReportViewModel vm);
}

/// <summary>
/// 2026-11-28: every number of the menu pages (costs, margins, KPIs, the cost report, «أين يُستخدم الصنف», the Excel) —
/// computed LIVE from the items' current costs through Application/Menu/RecipeCosting (nothing stored). Costs are company-wide
/// (not branch data); callers gate them with MenuAccess.CanSeeCostsAsync.
/// </summary>
public class MenuMetricsService : IMenuMetricsService
{
    private readonly IApplicationDbContext _context;
    private readonly IMoneySettingsService _money;
    private readonly MenuOptions _options;

    public MenuMetricsService(IApplicationDbContext context, IMoneySettingsService money, IOptions<MenuOptions> options)
    {
        _context = context;
        _money = money;
        _options = options.Value;
    }

    public async Task<MenuSettings> SettingsAsync(CancellationToken ct) => new(_options, await _money.GetAsync(ct));

    public async Task<Dictionary<int, CostingItem>> CostingItemsAsync(CancellationToken ct) =>
        (await _context.InventoryItems.AsNoTracking().ToListAsync(ct))
        .ToDictionary(i => i.Id, i => new CostingItem(i.Id, InventoryText.ItemName(i), i.RecipeUnit, i.RecipeUnitsPerStockUnit, i.CostPerStockUnit, i.IsActive));

    public async Task<List<ProductCostInfo>> ProductsAsync(CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        var items = await CostingItemsAsync(ct);
        var products = await _context.Products.AsNoTracking().Include(p => p.Category).Include(p => p.Sizes).ThenInclude(s => s.Overrides)
            .Include(p => p.RecipeLines).AsSplitQuery().ToListAsync(ct);
        return products
            .OrderBy(p => p.Category.SortOrder).ThenBy(p => p.CategoryId).ThenBy(p => p.SortOrder).ThenBy(p => p.Id)
            .Select(p => Cost(p, items, settings)).ToList();
    }

    /// <summary>Costs a loaded product (sizes + overrides + lines) — the only place a ProductCostInfo is built.</summary>
    public static ProductCostInfo Cost(Product p, IReadOnlyDictionary<int, CostingItem> items, MenuSettings settings)
    {
        var lines = p.RecipeLines.OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
            .Select(l => new CostingLine(l.ItemId, l.Quantity, l.ScalesWithSize)).ToList();
        var sizes = p.Sizes.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).Select(s =>
        {
            var cost = RecipeCosting.CostForSize(lines, items, s.SizeFactor, s.Overrides.ToDictionary(o => o.ItemId, o => o.Quantity));
            var net = RecipeCosting.NetPrice(s.BasePrice, settings.Options.PricesIncludeVat, settings.Money.VatRatePercent);
            return new SizeCostInfo
            {
                SizeId = s.Id, Name = MenuText.SizeName(s), Factor = s.SizeFactor, Price = s.BasePrice, NetPrice = net, Cost = cost,
                CostPercent = RecipeCosting.CostPercent(net, cost.Total), Margin = RecipeCosting.Margin(net, cost.Total),
                MarginPercent = RecipeCosting.MarginPercent(net, cost.Total)
            };
        }).ToList();
        var baseSize = sizes.FirstOrDefault(s => s.Factor == 1m) ?? sizes.FirstOrDefault();
        if (baseSize is not null) baseSize.IsBase = true;
        var missing = lines.Where(l => RecipeCosting.CostPerRecipeUnit(items.GetValueOrDefault(l.ItemId)?.CostPerStockUnit,
                items.GetValueOrDefault(l.ItemId)?.RecipeUnitsPerStockUnit) is null)
            .Select(l => items.GetValueOrDefault(l.ItemId)?.Name ?? "#" + l.ItemId).ToList();
        return new ProductCostInfo
        {
            Id = p.Id, Name = MenuText.ProductName(p), Code = p.Code, CategoryId = p.CategoryId, CategoryName = MenuText.CategoryName(p.Category),
            CategorySort = p.Category.SortOrder, SortOrder = p.SortOrder, IsActive = p.IsActive, CategoryActive = p.Category.IsActive,
            HasImage = p.ImageFile != null, LineCount = lines.Count, Sizes = sizes, MissingItems = missing
        };
    }

    public MenuKpis Kpis(IReadOnlyList<ProductCostInfo> products, MenuOptions options)
    {
        var onMenu = products.Where(p => p.IsOnMenu).ToList();
        var costed = onMenu.Where(p => p.IsComplete && p.Base?.CostPercent is not null).ToList();
        var high = costed.Where(p => p.Base!.CostPercent > options.HighCostPercent).ToList();
        return new MenuKpis
        {
            Products = onMenu.Count,
            Categories = onMenu.Select(p => p.CategoryId).Distinct().Count(),
            AverageCostPercent = costed.Count == 0 ? null : costed.Average(p => p.Base!.CostPercent!.Value),
            WithoutRecipe = onMenu.Count(p => !p.HasRecipe),
            Incomplete = onMenu.Count(p => p.HasRecipe && !p.IsComplete),
            HighCost = high.Count,
            HighCostNames = high.OrderByDescending(p => p.Base!.CostPercent).Select(p => p.Name).Take(3).ToList()
        };
    }

    public async Task<CostReportViewModel> CostReportAsync(CostReportFilter filter, CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        var products = await ProductsAsync(ct);
        var categories = await _context.ProductCategories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToListAsync(ct);
        var shown = products.Where(p => filter.IncludeInactive || p.IsOnMenu);
        if (filter.CategoryId is int cid) shown = shown.Where(p => p.CategoryId == cid);
        var list = shown.ToList();

        var rows = list.Where(p => p.HasRecipe).SelectMany(p => p.Sizes.Select(s => new CostReportRow
        {
            ProductId = p.Id, Product = p.Name, Code = p.Code, Category = p.CategoryName, IsActive = p.IsOnMenu, Size = s.Name, Factor = s.Factor,
            Price = s.Price, NetPrice = s.NetPrice, Cost = s.Cost.Total, Margin = s.Margin, MarginPercent = s.MarginPercent, CostPercent = s.CostPercent,
            Tone = MenuText.CostTone(s.CostPercent, settings.Options)
        }));
        if (filter.UnderMargin is decimal m)
            rows = rows.Where(r => r.MarginPercent is decimal mp && mp < m);
        return new CostReportViewModel
        {
            Filter = filter,
            Settings = settings,
            Categories = categories.Select(c => new OptionItem(c.Id, MenuText.CategoryName(c))).ToList(),
            // sorted: highest cost % first, then the incomplete ones (no number) by name
            Rows = rows.OrderByDescending(r => r.CostPercent.HasValue).ThenByDescending(r => r.CostPercent).ThenBy(r => r.Product).ThenBy(r => r.Factor).ToList(),
            Incomplete = list.Where(p => p.HasRecipe && !p.IsComplete)
                .Select(p => new IncompleteProductRow(p.Id, p.Name, p.CategoryName, p.MissingItems)).ToList(),
            WithoutRecipe = list.Where(p => !p.HasRecipe).Select(p => new IncompleteProductRow(p.Id, p.Name, p.CategoryName, new List<string>())).ToList()
        };
    }

    public async Task<ItemUsageViewModel?> ItemUsageAsync(int itemId, CancellationToken ct)
    {
        var item = await _context.InventoryItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct);
        if (item is null)
            return null;
        var settings = await SettingsAsync(ct);
        var productIds = await _context.RecipeLines.AsNoTracking().Where(l => l.ItemId == itemId).Select(l => l.ProductId).Distinct().ToListAsync(ct);
        var products = (await ProductsAsync(ct)).Where(p => productIds.Contains(p.Id)).ToList();
        var rows = products.SelectMany(p => p.Sizes.Select(s =>
        {
            var line = s.Cost.Lines.First(l => l.ItemId == itemId);
            return new ItemUsageRow
            {
                ProductId = p.Id, Product = p.Name, Category = p.CategoryName, IsActive = p.IsOnMenu, Size = s.Name, Quantity = line.Quantity,
                Overridden = line.Overridden, ItemCost = line.Cost, SizeCost = s.Cost.Total, Price = s.Price, CostPercent = s.CostPercent,
                Tone = MenuText.CostTone(s.CostPercent, settings.Options)
            };
        })).ToList();
        var history = await _context.ItemCostHistories.AsNoTracking().Where(h => h.ItemId == itemId).OrderByDescending(h => h.ChangedAt).ThenByDescending(h => h.Id)
            .Take(20).ToListAsync(ct);
        return new ItemUsageViewModel
        {
            ItemId = item.Id, Name = InventoryText.ItemName(item), ErpCode = item.ErpCode, UomText = item.UomText, RecipeUnit = item.RecipeUnit,
            UnitsPerStockUnit = item.RecipeUnitsPerStockUnit, CostPerStockUnit = item.CostPerStockUnit,
            CostPerRecipeUnit = RecipeCosting.CostPerRecipeUnit(item.CostPerStockUnit, item.RecipeUnitsPerStockUnit),
            CostChangedAt = item.CostChangedAt, Settings = settings, Rows = rows, ProductCount = products.Count,
            History = history.Select(h => new ItemCostHistoryRow(h.ChangedAt, h.OldCost, h.NewCost, h.UserId)).ToList()
        };
    }

    public byte[] CostExcel(CostReportViewModel vm)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(Sheet(UiText.T("تكلفة المنتجات")));
        ws.RightToLeft = !UiLanguage.IsEnglish;
        var currency = MoneyText.Currency(vm.Settings.Money);
        var headers = new[]
        {
            UiText.T("التصنيف"), UiText.T("المنتج"), UiText.T("الكود"), UiText.T("الحجم"), UiText.T("المعامل"),
            UiText.T("السعر ({0})", currency), UiText.T("السعر الصافي"), UiText.T("التكلفة"), UiText.T("الهامش"),
            UiText.T("هامش الربح %"), UiText.T("نسبة التكلفة %"), UiText.T("الحالة")
        };
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        ws.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var row in vm.Rows)
        {
            ws.Cell(r, 1).Value = row.Category;
            ws.Cell(r, 2).Value = row.Product;
            ws.Cell(r, 3).Value = row.Code ?? string.Empty;
            ws.Cell(r, 4).Value = row.Size;
            ws.Cell(r, 5).Value = row.Factor;
            ws.Cell(r, 6).Value = Round(row.Price);
            ws.Cell(r, 7).Value = Round(row.NetPrice);
            SetOrBlank(ws.Cell(r, 8), row.Cost is decimal c1 ? Round(c1) : null);
            SetOrBlank(ws.Cell(r, 9), row.Margin is decimal m ? Round(m) : null);
            SetOrBlank(ws.Cell(r, 10), row.MarginPercent is decimal mp ? Round1(mp) : null);
            SetOrBlank(ws.Cell(r, 11), row.CostPercent is decimal cp ? Round1(cp) : null);
            ws.Cell(r, 12).Value = row.Cost is null ? UiText.T("غير مكتمل") : (row.IsActive ? UiText.T("في المنيو") : UiText.T("موقوف"));
            r++;
        }
        ws.Range(2, 6, Math.Max(2, r - 1), 9).Style.NumberFormat.Format = "#,##0.00";
        ws.Range(2, 10, Math.Max(2, r - 1), 11).Style.NumberFormat.Format = "0.0";
        ws.Columns().AdjustToContents();

        var ws2 = wb.Worksheets.Add(Sheet(UiText.T("تكلفة غير مكتملة")));
        ws2.RightToLeft = !UiLanguage.IsEnglish;
        ws2.Cell(1, 1).Value = UiText.T("المنتج");
        ws2.Cell(1, 2).Value = UiText.T("التصنيف");
        ws2.Cell(1, 3).Value = UiText.T("مكونات من غير تكلفة");
        ws2.Row(1).Style.Font.Bold = true;
        r = 2;
        foreach (var p in vm.Incomplete)
        {
            ws2.Cell(r, 1).Value = p.Name;
            ws2.Cell(r, 2).Value = p.Category;
            ws2.Cell(r, 3).Value = string.Join("، ", p.MissingItems);
            r++;
        }
        foreach (var p in vm.WithoutRecipe)
        {
            ws2.Cell(r, 1).Value = p.Name;
            ws2.Cell(r, 2).Value = p.Category;
            ws2.Cell(r, 3).Value = UiText.T("بدون وصفة");
            r++;
        }
        ws2.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>The same rounding as the screen (MenuText.Amount / Percent) so the Excel equals the page.</summary>
    private static decimal Round(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);
    private static decimal Round1(decimal v) => decimal.Round(v, 1, MidpointRounding.AwayFromZero);

    private static void SetOrBlank(IXLCell cell, decimal? v)
    {
        if (v is decimal d) cell.Value = d;
        else cell.Value = "—";
    }

    private static string Sheet(string name) => name.Length > 31 ? name[..31] : name;
}
