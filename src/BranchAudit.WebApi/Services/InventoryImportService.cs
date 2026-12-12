using System.Globalization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Application.Menu;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public interface IInventoryImportService
{
    /// <summary>Reads sheet «01» of the branch inventory workbook and creates / updates the catalog (or only reports when
    /// <paramref name="preview"/>). Errors (not a workbook, no sheet «01») come back in <paramref name="errors"/>.</summary>
    Task<InventoryImportReport?> ImportAsync(Stream xlsx, string fileName, bool preview, string userId, bool canEditCosts, List<string> errors, CancellationToken ct);
}

/// <summary>
/// 2026-11-22: Inventory — the item import from «… branch daily inventory sheet ….xlsx», sheet «01» ONLY (the other
/// sheets — receipt confirmation, EXTRA ORDER, Summary, days 02–31 — are replaced by the system and never read).
/// The workbook is opened read-only (ClosedXML, from the upload stream; nothing is written back).
/// Layout: header row 1; a SECTION row has column B empty and text in D; an ITEM row has a number in B, ERP CODE in C
/// (may be empty), name in D, category in E, UOM in F. A numbered row with no name is a blank placeholder → skipped.
/// A section header with no items under it («coffe&bakery products», «packaging») creates nothing.
/// Idempotent: an item is matched by ERP code, else by normalized name (ItemNames.Key); a second run of the same file
/// creates / updates nothing. On update: section, category, UOM (+ parsed fields), order and a missing ERP code are
/// refreshed; the name only while it still equals the last imported text; MinWarehouseQty, NameEn and IsActive are never
/// touched. UOMs are parsed only when unambiguous (UomParser) — the rest are listed in the report, never guessed.
/// 2026-11-28 (menu & recipes): OPTIONAL row-1 columns «Recipe Unit» / «Recipe Units per UOM» / «Cost» (or the Arabic
/// headers) fill the unit bridge + cost through ItemCostService — only for cost editors (MenuAccess); an empty cell never
/// clears a filled value.
/// </summary>
public class InventoryImportService : IInventoryImportService
{
    public const string SheetName = "01";

    /// <summary>Arabic names for the sheet's section headers (by ItemNames.Key). An unknown header keeps its own text.
    /// Editable afterwards on «الأقسام»; a re-import finds the section by its SourceKey, not by this name.</summary>
    private static readonly Dictionary<string, string> SectionNamesAr = new()
    {
        ["DESSERT"] = "الحلويات",
        ["BAKERY"] = "المخبوزات",
        ["COLD DRINKS"] = "المشروبات الباردة",
        ["COOFFEE BEANS"] = "البن والقهوة",
        ["ADDITIONS&SAUCE"] = "الإضافات والصوصات",
        ["MILK"] = "الألبان",
        ["CONSUMBLES"] = "المستهلكات والتغليف",
        ["CLEANING MATERIALS"] = "مواد النظافة",
        ["ONLINE STORE SHOP"] = "منتجات المتجر"
    };

    private static readonly Dictionary<string, ItemCategory> Categories = new()
    {
        ["FOOD"] = ItemCategory.Food,
        ["SEMI FINISH GOODS"] = ItemCategory.SemiFinishGoods,
        ["BEVERAGE"] = ItemCategory.Beverage,
        ["PACKAGING"] = ItemCategory.Packaging,
        ["CONSUMABLE"] = ItemCategory.Consumable,
        ["PRODUCTS"] = ItemCategory.Products
    };

    private readonly IApplicationDbContext _context;

    public InventoryImportService(IApplicationDbContext context) => _context = context;

    private sealed record SheetRow(int Row, int No, string? Erp, string Name, string CategoryText, string Uom, string SectionKey, string SectionText,
        string? RecipeUnit = null, string? UnitsPerUom = null, string? Cost = null);

    public async Task<InventoryImportReport?> ImportAsync(Stream xlsx, string fileName, bool preview, string userId, bool canEditCosts, List<string> errors, CancellationToken ct)
    {
        var report = new InventoryImportReport { FileName = fileName };
        List<SheetRow> rows;
        try
        {
            rows = ReadSheet(xlsx, report, errors);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add(UiText.T("الملف مش Excel صالح (.xlsx) أو مقفول بكلمة سر."));
            return null;
        }
        if (errors.Count > 0)
            return null;

        var now = DateTime.UtcNow;
        var sections = await _context.ItemSections.ToListAsync(ct);
        var items = await _context.InventoryItems.ToListAsync(ct);
        var byErp = items.Where(i => i.ErpCode != null).ToDictionary(i => i.ErpCode!, StringComparer.OrdinalIgnoreCase);
        var matched = new HashSet<InventoryItem>();
        var seenErp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>();
        var perSection = new Dictionary<string, int[]>(); // section → created, updated, unchanged, skipped
        var uomIssues = new Dictionary<(string Uom, string Issue), int>();
        var sectionOrder = 0;
        var sectionByKey = new Dictionary<string, ItemSection>();

        ItemSection SectionFor(SheetRow r)
        {
            if (sectionByKey.TryGetValue(r.SectionKey, out var s))
                return s;
            s = sections.FirstOrDefault(x => x.SourceKey == r.SectionKey);
            if (s is null)
            {
                s = new ItemSection
                {
                    Name = SectionNamesAr.GetValueOrDefault(r.SectionKey, r.SectionText),
                    NameEn = r.SectionText,
                    SourceKey = r.SectionKey,
                    SortOrder = (sections.Count == 0 ? 0 : sections.Max(x => x.SortOrder)) + 10 * (++sectionOrder),
                    CreatedAt = now,
                    CreatedBy = userId
                };
                _context.ItemSections.Add(s);
                report.SectionsCreated++;
            }
            sectionByKey[r.SectionKey] = s;
            return s;
        }

        // 2026-11-28 (menu & recipes): the OPTIONAL columns — applied only for cost editors; an empty cell never clears a
        // filled value; the bridge needs both the unit and the count (from the file or already on the item).
        var applyCosts = canEditCosts && report.HasCostColumns;
        if (report.HasCostColumns && !canEditCosts)
            report.CostColumnsIgnored = true;

        bool ApplyCostColumns(InventoryItem item, SheetRow r)
        {
            var changedHere = false;
            string? unit = null;
            decimal? per = null;
            if (!string.IsNullOrEmpty(r.RecipeUnit))
            {
                unit = MenuRules.RecipeUnits.Select(u => u.Code).FirstOrDefault(c => string.Equals(c, r.RecipeUnit, StringComparison.OrdinalIgnoreCase));
                if (unit is null)
                    report.CostNotes.Add(new ImportRowNote(r.Row, r.Name, UiText.T("وحدة الوصفة «{0}» مش من القائمة", r.RecipeUnit)));
            }
            if (!string.IsNullOrEmpty(r.UnitsPerUom))
            {
                if (decimal.TryParse(r.UnitsPerUom, NumberStyles.Number, CultureInfo.InvariantCulture, out var p) && MenuRules.IsValidUnitsPerStock(p)) per = p;
                else report.CostNotes.Add(new ImportRowNote(r.Row, r.Name, UiText.T("عدد وحدات الوصفة «{0}» مش رقم صحيح", r.UnitsPerUom)));
            }
            if (unit is not null || per is not null)
            {
                var newUnit = unit ?? item.RecipeUnit;
                var newPer = per ?? item.RecipeUnitsPerStockUnit;
                if (newUnit is null || newPer is null)
                    report.CostNotes.Add(new ImportRowNote(r.Row, r.Name, UiText.T("وحدة الوصفة وعددها لازم يتكتبوا مع بعض")));
                else if (ItemCostService.SetBridge(item, newUnit, newPer))
                {
                    report.BridgesSet++;
                    changedHere = true;
                }
            }
            if (!string.IsNullOrEmpty(r.Cost))
            {
                if (decimal.TryParse(r.Cost, NumberStyles.Number, CultureInfo.InvariantCulture, out var c) && MenuRules.IsValidCost(c))
                {
                    if (ItemCostService.SetCost(_context, item, c, userId, now))
                    {
                        report.CostsSet++;
                        changedHere = true;
                    }
                }
                else report.CostNotes.Add(new ImportRowNote(r.Row, r.Name, UiText.T("التكلفة «{0}» مش رقم صحيح", r.Cost)));
            }
            return changedHere;
        }

        void Count(SheetRow r, int index)
        {
            if (!perSection.TryGetValue(r.SectionText, out var c))
                perSection[r.SectionText] = c = new int[4];
            c[index]++;
        }

        foreach (var r in rows)
        {
            if (!Categories.TryGetValue(r.CategoryText.ToUpperInvariant(), out var category))
            {
                report.SkippedRows.Add(new ImportRowNote(r.Row, r.Name, UiText.T("تصنيف غير معروف «{0}»", r.CategoryText)));
                Count(r, 3);
                continue;
            }
            if (r.Uom.Length == 0)
            {
                report.SkippedRows.Add(new ImportRowNote(r.Row, r.Name, UiText.T("وحدة القياس فاضية")));
                Count(r, 3);
                continue;
            }
            var nameKey = ItemNames.Key(r.Name);
            if (r.Erp is not null && !seenErp.Add(r.Erp))
            {
                report.SkippedRows.Add(new ImportRowNote(r.Row, r.Name, UiText.T("كود ERP مكرر في الملف «{0}»", r.Erp)));
                Count(r, 3);
                continue;
            }
            if (r.Erp is null && !seenNames.Add(nameKey))
            {
                report.SkippedRows.Add(new ImportRowNote(r.Row, r.Name, UiText.T("اسم مكرر في الملف من غير كود ERP")));
                Count(r, 3);
                continue;
            }
            seenNames.Add(nameKey);

            // ERP code first; else the normalized name (the last imported text, or the current name).
            InventoryItem? item = null;
            if (r.Erp is not null && byErp.TryGetValue(r.Erp, out var byCode))
                item = byCode;
            item ??= items.FirstOrDefault(i => !matched.Contains(i)
                && (r.Erp is null || i.ErpCode is null)
                && (ItemNames.Key(i.ImportedName) == nameKey || ItemNames.Key(i.Name) == nameKey));
            if (item is not null && !matched.Add(item))
            {
                report.SkippedRows.Add(new ImportRowNote(r.Row, r.Name, UiText.T("بيطابق صنف تاني في نفس الملف")));
                Count(r, 3);
                continue;
            }

            var uomText = UomParser.Clean(r.Uom);
            var uom = UomParser.Parse(uomText);
            if (!uom.IsComplete)
                uomIssues[(uomText, uom.Issue!)] = uomIssues.GetValueOrDefault((uomText, uom.Issue!)) + 1;
            if (r.Erp is null)
                report.WithoutErp.Add(new ImportRowNote(r.Row, r.Name, string.Empty));

            var section = SectionFor(r);
            var sortOrder = r.No;
            if (item is null)
            {
                item = new InventoryItem
                {
                    ErpCode = r.Erp, Name = r.Name, ImportedName = r.Name, Section = section, Category = category,
                    UomText = uomText, PackLabel = uom.PackLabel, PackSize = uom.PackSize, BaseUnit = uom.BaseUnit,
                    SortOrder = sortOrder, CreatedAt = now, CreatedBy = userId
                };
                _context.InventoryItems.Add(item);
                items.Add(item);
                matched.Add(item);
                if (r.Erp is not null) byErp[r.Erp] = item;
                report.Created++;
                Count(r, 0);
                if (applyCosts) ApplyCostColumns(item, r);
                continue;
            }

            var changed = false;
            void Set<T>(T current, T value, Action<T> apply)
            {
                if (EqualityComparer<T>.Default.Equals(current, value)) return;
                apply(value);
                changed = true;
            }
            if (item.ErpCode is null && r.Erp is not null) Set(item.ErpCode, r.Erp, v => item.ErpCode = v);
            if (item.ImportedName != r.Name)
            {
                if (item.ImportedName is null || item.Name == item.ImportedName) Set(item.Name, r.Name, v => item.Name = v);
                Set(item.ImportedName, r.Name, v => item.ImportedName = v);
            }
            if (item.Section != section && item.SectionId != section.Id) { item.Section = section; changed = true; }
            Set(item.Category, category, v => item.Category = v);
            Set(item.UomText, uomText, v => item.UomText = v);
            Set(item.PackLabel, uom.PackLabel, v => item.PackLabel = v);
            Set(item.PackSize, uom.PackSize, v => item.PackSize = v);
            Set(item.BaseUnit, uom.BaseUnit, v => item.BaseUnit = v);
            Set(item.SortOrder, sortOrder, v => item.SortOrder = v);
            if (applyCosts && ApplyCostColumns(item, r)) changed = true;
            if (changed)
            {
                item.UpdatedAt = now;
                item.UpdatedBy = userId;
                report.Updated++;
                Count(r, 1);
            }
            else
            {
                report.Unchanged++;
                Count(r, 2);
            }
        }

        report.Skipped = report.SkippedRows.Count;
        report.PerSection = perSection.Select(kv => new ImportSectionCount(kv.Key, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3])).ToList();
        report.UnparsedUoms = uomIssues.Select(kv => new ImportUomNote(kv.Key.Uom, kv.Key.Issue, kv.Value))
            .OrderByDescending(u => u.Items).ThenBy(u => u.UomText, StringComparer.Ordinal).ToList();

        if (!preview)
        {
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                errors.Add(UiText.T("تعذّر الحفظ — فيه كود ERP في الملف مستخدم لصنف تاني. راجع الأصناف وجرّب تاني."));
                return null;
            }
        }
        return report;
    }

    private static List<SheetRow> ReadSheet(Stream xlsx, InventoryImportReport report, List<string> errors)
    {
        using var workbook = new XLWorkbook(xlsx);
        if (!workbook.TryGetWorksheet(SheetName, out var sheet))
        {
            errors.Add(UiText.T("الملف مفيهوش شيت «{0}» — ارفع ملف الجرد اليومي للفرع.", SheetName));
            return new List<SheetRow>();
        }

        var rows = new List<SheetRow>();
        var last = sheet.LastRowUsed()?.RowNumber() ?? 0;

        // 2026-11-28: optional cost columns, found by their row-1 header (anywhere in the row). Absent = nothing changes.
        int? unitCol = null, perCol = null, costCol = null;
        var lastCol = sheet.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 0;
        for (var c = 1; c <= lastCol; c++)
        {
            var h = string.Join(' ', Text(sheet.Cell(1, c)).ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (h is "RECIPE UNIT" or "وحدة الوصفة") unitCol ??= c;
            else if (h is "RECIPE UNITS PER UOM" or "UNITS PER UOM" or "وحدات الوصفة لكل وحدة") perCol ??= c;
            else if (h is "COST" or "UNIT COST" or "COST PER UOM" or "التكلفة" or "تكلفة الوحدة") costCol ??= c;
        }
        report.HasCostColumns = unitCol is not null || perCol is not null || costCol is not null;
        string? Optional(int r, int? col) => col is int c ? (Text(sheet.Cell(r, c)) is { Length: > 0 } t ? t : null) : null;
        string? sectionText = null;
        for (var r = 2; r <= last; r++)
        {
            var b = Text(sheet.Cell(r, InventorySheetLayout.NoColumn));
            var d = ItemNames.Clean(Text(sheet.Cell(r, InventorySheetLayout.NameColumn)));
            if (b.Length == 0)
            {
                if (d.Length > 0)
                    sectionText = d; // section header (one with no items under it never creates a section)
                continue;
            }
            if (!int.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out var no))
                continue;
            if (d.Length == 0)
            {
                report.BlankPlaceholders++;
                continue;
            }
            report.NamedRows++;
            if (sectionText is null)
            {
                report.SkippedRows.Add(new ImportRowNote(r, d, UiText.T("الصنف قبل أول قسم")));
                continue;
            }
            var erp = Text(sheet.Cell(r, InventorySheetLayout.ErpColumn));
            rows.Add(new SheetRow(r, no, erp.Length == 0 ? null : erp, d, Text(sheet.Cell(r, 5)), Text(sheet.Cell(r, 6)),
                ItemNames.Key(sectionText), sectionText, Optional(r, unitCol), Optional(r, perCol), Optional(r, costCol)));
        }
        return rows;
    }

    private static string Text(IXLCell cell) => InventorySheetLayout.Text(cell);
}

/// <summary>
/// 2026-11-28: the layout of a day sheet of the branch daily inventory workbook (sheet «01» … «31»), shared by the item
/// import (phase 1) and the opening-balance upload (phase 2): B = NO., C = ERP CODE, D = Product Details, E = Categories,
/// F = UOM, G = Opening Stock, K = Stock On Hand. A section header = B empty + text in D; an item row = a number in B.
/// </summary>
public static class InventorySheetLayout
{
    public const int NoColumn = 2;
    public const int ErpColumn = 3;
    public const int NameColumn = 4;
    public const int OpeningColumn = 7;
    public const int StockOnHandColumn = 11;

    /// <summary>A cell as text: numbers without a format («3200018», not «3.2E+06»), text trimmed.</summary>
    public static string Text(IXLCell cell)
    {
        var v = cell.Value;
        if (v.IsBlank) return string.Empty;
        if (v.IsNumber) return v.GetNumber().ToString("0.#########", CultureInfo.InvariantCulture);
        return cell.GetFormattedString().Trim();
    }
}
