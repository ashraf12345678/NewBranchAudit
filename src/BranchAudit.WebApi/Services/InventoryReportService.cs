using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services;

public interface IInventoryReportService
{
    /// <summary>The branches the user's ViewBranchInventory scope covers (∩ IBranchAccessService), and whether the
    /// all-branches view is allowed (scope «الكل»).</summary>
    Task<(List<OptionItem> Branches, bool CanPickAll)> BranchesAsync(ClaimsPrincipal user, CancellationToken ct);

    /// <summary>«ملخص الشهر». Null = the branch is outside the scope (403).</summary>
    Task<InventoryMonthlyReport?> MonthlyAsync(ClaimsPrincipal user, InventoryMonthlyFilter filter, CancellationToken ct);

    /// <summary>«تقرير الطلبات والاستلام». Null = outside the scope (403).</summary>
    Task<InventoryOrdersReport?> OrdersAsync(ClaimsPrincipal user, int branchId, DateOnly month, CancellationToken ct);

    byte[] MonthlyExcel(InventoryMonthlyReport report, InventoryMonthlyFilter filter);
    byte[] OrdersExcel(InventoryOrdersReport report, DateOnly month);
}

/// <summary>
/// 2026-11-28: Inventory phase 2 — every number of «ملخص الشهر» and «تقرير الطلبات والاستلام» (and their Excel exports),
/// in one place, like SalesMetricsService. Scope = ViewBranchInventory (IOrgScopeService) ∩
/// IBranchAccessService.GetAccessibleBranchIdsAsync.
///   • «ملخص الشهر» reads ONLY the snapshots of CLOSED days in the month: Total Ordered / Received (all received, incl. from
///     branches) / Sales / the four wastages / Transfer out / Transfer in (part of Received) / Total Variance = the SUM of
///     the daily variances (the workbook's Summary reads day 31 only — a known defect, not copied) / Opening = the first
///     closed day's opening / Closing = the last closed day's closing / the day notes. All branches = the sum per item.
///   • «تقرير الطلبات والاستلام» = the branch orders submitted in the month (business day; not Draft / Cancelled /
///     Rejected): per item per order ordered / sent / received / variance (received − sent, the workbook's formula) + totals.
/// </summary>
public class InventoryReportService : IInventoryReportService
{
    private static readonly StockRequestStatus[] NotOrdered = { StockRequestStatus.Draft, StockRequestStatus.Cancelled, StockRequestStatus.Rejected };

    private readonly IApplicationDbContext _context;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IBranchAccessService _access;
    private readonly SalesOptions _salesOptions;

    public InventoryReportService(IApplicationDbContext context, IAuthorizationService authorization, IOrgScopeService scope,
        IBranchAccessService access, IOptions<SalesOptions> salesOptions)
    {
        _context = context;
        _authorization = authorization;
        _scope = scope;
        _access = access;
        _salesOptions = salesOptions.Value;
    }

    public static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);

    public async Task<(List<OptionItem> Branches, bool CanPickAll)> BranchesAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!(await _authorization.AuthorizeAsync(user, Policies.ViewBranchInventory)).Succeeded)
            return (new List<OptionItem>(), false);
        var spec = await _scope.ScopeAsync(user, Policies.ViewBranchInventory);
        var accessible = await _access.GetAccessibleBranchIdsAsync();
        var q = _context.Branches.AsNoTracking().Where(b => b.IsActive);
        if (!spec.IsAll)
        {
            var ids = spec.BranchIds;
            q = q.Where(b => ids.Contains(b.Id));
        }
        if (accessible is not null)
            q = q.Where(b => accessible.Contains(b.Id));
        var english = UiLanguage.IsEnglish;
        var list = await q.OrderBy(b => b.Name).Select(b => new OptionItem(b.Id, english && b.NameEn != null ? b.NameEn : b.Name)).ToListAsync(ct);
        return (list, spec.IsAll && list.Count > 1);
    }

    // ===================================================================== «ملخص الشهر»

    public async Task<InventoryMonthlyReport?> MonthlyAsync(ClaimsPrincipal user, InventoryMonthlyFilter filter, CancellationToken ct)
    {
        var (branches, canPickAll) = await BranchesAsync(user, ct);
        List<int> branchIds;
        if (filter.BranchId == 0 && canPickAll)
            branchIds = branches.Select(b => b.Id).ToList();
        else if (branches.Any(b => b.Id == filter.BranchId))
            branchIds = new List<int> { filter.BranchId };
        else
            return null;

        var from = MonthStart(filter.Month);
        var to = from.AddMonths(1);
        var rows = await _context.BranchInventoryEntries.AsNoTracking()
            .Where(e => branchIds.Contains(e.Day.BranchId) && e.Day.Status == BranchInventoryDayStatus.Closed
                && e.Day.BusinessDate >= from && e.Day.BusinessDate < to)
            .Select(e => new
            {
                e.ItemId, e.Day.BranchId, e.Day.BusinessDate, e.SnapOrdered, e.SnapReceived, e.SnapTransferIn, e.Sales, e.SalesFromRecipes,
                e.WastageOverStock, e.WastageOverProduction, e.ExternalDamage, e.InternalDamage, e.TransferQty, e.SnapVariance,
                e.SnapOpening, e.SnapClosing, e.Note
            }).ToListAsync(ct);
        var days = await _context.BranchInventoryDays.AsNoTracking()
            .Where(d => branchIds.Contains(d.BranchId) && d.Status == BranchInventoryDayStatus.Closed && d.BusinessDate >= from && d.BusinessDate < to)
            .Select(d => new { d.BranchId, d.BusinessDate }).ToListAsync(ct);
        var firstDay = days.GroupBy(d => d.BranchId).ToDictionary(g => g.Key, g => g.Min(d => d.BusinessDate));
        var lastDay = days.GroupBy(d => d.BranchId).ToDictionary(g => g.Key, g => g.Max(d => d.BusinessDate));

        var items = await _context.InventoryItems.AsNoTracking().Include(i => i.Section)
            .OrderBy(i => i.Section.SortOrder).ThenBy(i => i.SectionId).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);
        var withRows = rows.Select(r => r.ItemId).ToHashSet();
        var q = filter.Q?.Trim().ToLowerInvariant();

        var report = new InventoryMonthlyReport
        {
            Scope = branchIds.Count == 1 ? branches.First(b => b.Id == branchIds[0]).Label : UiText.T("كل الفروع"),
            ClosedDays = days.Count
        };
        var no = 0;
        foreach (var item in items.Where(i => (i.IsActive && i.Section.IsActive) || withRows.Contains(i.Id)))
        {
            var mine = rows.Where(r => r.ItemId == item.Id).ToList();
            var row = new InventoryMonthlyRow
            {
                No = ++no, ErpCode = item.ErpCode, Name = InventoryText.ItemName(item), Category = item.Category, UomText = item.UomText,
                Ordered = mine.Sum(r => r.SnapOrdered ?? 0),
                Received = mine.Sum(r => r.SnapReceived ?? 0),
                Sales = mine.Sum(r => r.Sales),
                SalesFromRecipes = mine.Sum(r => r.SalesFromRecipes ?? 0), // 2026-12-01 (phase 4); null on older days = 0
                WastageOverStock = mine.Sum(r => r.WastageOverStock),
                WastageOverProduction = mine.Sum(r => r.WastageOverProduction),
                ExternalDamage = mine.Sum(r => r.ExternalDamage),
                InternalDamage = mine.Sum(r => r.InternalDamage),
                TransferOut = mine.Sum(r => r.TransferQty),
                TransferIn = mine.Sum(r => r.SnapTransferIn ?? 0),
                // the SUM of the daily variances (not the last day's — the workbook's defect)
                Variance = mine.Sum(r => r.SnapVariance ?? 0),
                Opening = mine.Where(r => firstDay.TryGetValue(r.BranchId, out var f) && r.BusinessDate == f).Sum(r => r.SnapOpening ?? 0),
                Closing = mine.Where(r => lastDay.TryGetValue(r.BranchId, out var l) && r.BusinessDate == l).Sum(r => r.SnapClosing ?? 0),
                Notes = string.Join(" · ", mine.Where(r => !string.IsNullOrWhiteSpace(r.Note)).OrderBy(r => r.BusinessDate)
                    .Select(r => r.BusinessDate.ToString("dd", System.Globalization.CultureInfo.InvariantCulture) + ": " + r.Note))
            };
            row.HasActivity = row.Ordered != 0 || row.Received != 0 || row.Sales != 0 || row.SalesFromRecipes != 0 || row.WastageOverStock != 0 || row.WastageOverProduction != 0
                || row.ExternalDamage != 0 || row.InternalDamage != 0 || row.TransferOut != 0 || row.Variance != 0 || row.Opening != 0 || row.Closing != 0;
            if (string.IsNullOrEmpty(row.Notes)) row.Notes = null;

            if (filter.SectionId is int sid && item.SectionId != sid) continue;
            if (filter.Moved && !row.HasActivity) continue;
            if (!string.IsNullOrEmpty(q) && !($"{row.Name} {item.Name} {item.ErpCode}".ToLowerInvariant().Contains(q))) continue;

            var sectionName = InventoryText.SectionName(item.Section);
            var section = report.Sections.LastOrDefault();
            if (section is null || section.Name != sectionName)
                report.Sections.Add(section = new InventoryMonthlySection { Name = sectionName });
            section.Rows.Add(row);
        }

        var all = report.Sections.SelectMany(s => s.Rows).ToList();
        report.Totals = new InventoryMonthlyTotals
        {
            Ordered = all.Sum(r => r.Ordered), Received = all.Sum(r => r.Received), Sales = all.Sum(r => r.Sales), SalesFromRecipes = all.Sum(r => r.SalesFromRecipes),
            WastageOverStock = all.Sum(r => r.WastageOverStock), WastageOverProduction = all.Sum(r => r.WastageOverProduction),
            ExternalDamage = all.Sum(r => r.ExternalDamage), InternalDamage = all.Sum(r => r.InternalDamage),
            TransferOut = all.Sum(r => r.TransferOut), TransferIn = all.Sum(r => r.TransferIn), Variance = all.Sum(r => r.Variance),
            Opening = all.Sum(r => r.Opening), Closing = all.Sum(r => r.Closing)
        };
        return report;
    }

    // ===================================================================== «تقرير الطلبات والاستلام»

    public async Task<InventoryOrdersReport?> OrdersAsync(ClaimsPrincipal user, int branchId, DateOnly month, CancellationToken ct)
    {
        var (branches, _) = await BranchesAsync(user, ct);
        var branch = branches.FirstOrDefault(b => b.Id == branchId);
        if (branch is null)
            return null;
        var from = MonthStart(month);
        var to = from.AddMonths(1);
        var cutoff = _salesOptions.NightShiftCutoffHour;
        var (fromUtc, _) = SalesBusinessDay.WideUtcWindow(from.AddDays(-1));
        var (_, toUtc) = SalesBusinessDay.WideUtcWindow(to);

        var requests = await _context.StockRequests.AsNoTracking().Include(r => r.Lines)
            .Where(r => r.BranchId == branchId && !NotOrdered.Contains(r.Status) && r.SubmittedAt >= fromUtc && r.SubmittedAt < toUtc)
            .ToListAsync(ct);
        requests = requests.Where(r => SalesBusinessDay.OfUtc(r.SubmittedAt!.Value, cutoff) is var d && d >= from && d < to)
            .OrderBy(r => r.SubmittedAt).ThenBy(r => r.Id).ToList();

        var report = new InventoryOrdersReport
        {
            BranchName = branch.Label,
            Orders = requests.Select(r => new InventoryOrderColumn(r.Id, r.Number, SalesBusinessDay.OfUtc(r.SubmittedAt!.Value, cutoff), r.Kind, r.Status)).ToList()
        };
        var itemIds = requests.SelectMany(r => r.Lines.Select(l => l.ItemId)).ToHashSet();
        var items = await _context.InventoryItems.AsNoTracking().Include(i => i.Section).Where(i => itemIds.Contains(i.Id))
            .OrderBy(i => i.Section.SortOrder).ThenBy(i => i.SectionId).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);
        var no = 0;
        foreach (var item in items)
        {
            var row = new InventoryOrdersRow
            {
                No = ++no, ErpCode = item.ErpCode, Name = InventoryText.ItemName(item), Category = item.Category, UomText = item.UomText,
                SectionName = InventoryText.SectionName(item.Section)
            };
            foreach (var r in requests)
                if (r.Lines.FirstOrDefault(l => l.ItemId == item.Id) is { } line)
                    row.Cells[r.Id] = new InventoryOrderCell(line.Requested, line.Sent, line.Received);
            report.Rows.Add(row);
        }
        return report;
    }

    // ===================================================================== Excel (ClosedXML)

    /// <summary>The workbook's «Summary» column order (+ «Transfer in» after TRANSFER, and Total Variance = the sum).</summary>
    public byte[] MonthlyExcel(InventoryMonthlyReport report, InventoryMonthlyFilter filter)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Summary");
        ws.RightToLeft = false;
        var heads = new[] { "NO.", "ERP CODE", "Product Details", "Categories", "UOM", "Total Order", "Total Received", "Total Sales",
            "Wastage", "", "", "", "TRANSFER", "Transfer in", "Total Variance", "Opening", "Closeing", "notes", "Recipe Sales (POS)" };
        for (var c = 0; c < heads.Length; c++) ws.Cell(1, c + 2).Value = heads[c];
        var subs = new[] { "over stock", "over production", "external damage", "internal damage" };
        for (var c = 0; c < subs.Length; c++) ws.Cell(2, 10 + c).Value = subs[c];
        ws.Range(1, 2, 2, 20).Style.Font.Bold = true;
        ws.Cell(1, 22).Value = report.Scope + " · " + filter.Month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

        var r = 3;
        foreach (var section in report.Sections)
        {
            ws.Cell(r, 4).Value = section.Name;
            ws.Cell(r, 4).Style.Font.Bold = true;
            r++;
            foreach (var x in section.Rows)
            {
                ws.Cell(r, 2).Value = x.No;
                ws.Cell(r, 3).Value = x.ErpCode ?? "";
                ws.Cell(r, 4).Value = x.Name;
                ws.Cell(r, 5).Value = InventoryText.Category(x.Category);
                ws.Cell(r, 6).Value = x.UomText;
                Num(ws, r, 7, x.Ordered); Num(ws, r, 8, x.Received); Num(ws, r, 9, x.Sales);
                Num(ws, r, 10, x.WastageOverStock); Num(ws, r, 11, x.WastageOverProduction); Num(ws, r, 12, x.ExternalDamage); Num(ws, r, 13, x.InternalDamage);
                Num(ws, r, 14, x.TransferOut); Num(ws, r, 15, x.TransferIn); Num(ws, r, 16, x.Variance); Num(ws, r, 17, x.Opening); Num(ws, r, 18, x.Closing);
                ws.Cell(r, 19).Value = x.Notes ?? "";
                Num(ws, r, 20, x.SalesFromRecipes); // 2026-12-01: appended after the workbook's columns (layout unchanged)
                r++;
            }
        }
        var t = report.Totals;
        ws.Cell(r, 4).Value = "TOTAL";
        Num(ws, r, 7, t.Ordered); Num(ws, r, 8, t.Received); Num(ws, r, 9, t.Sales);
        Num(ws, r, 10, t.WastageOverStock); Num(ws, r, 11, t.WastageOverProduction); Num(ws, r, 12, t.ExternalDamage); Num(ws, r, 13, t.InternalDamage);
        Num(ws, r, 14, t.TransferOut); Num(ws, r, 15, t.TransferIn); Num(ws, r, 16, t.Variance); Num(ws, r, 17, t.Opening); Num(ws, r, 18, t.Closing);
        Num(ws, r, 20, t.SalesFromRecipes);
        ws.Row(r).Style.Font.Bold = true;
        ws.Columns(2, 20).AdjustToContents(1, Math.Min(r, 400));
        return Save(wb);
    }

    /// <summary>The workbook's «receipt confirmation» layout: per order order / sending / receiving / Variance, then totals.</summary>
    public byte[] OrdersExcel(InventoryOrdersReport report, DateOnly month)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("receipt confirmation");
        var fixedHeads = new[] { "Sl NO:", "ERP CODE", "Product Details", "Categories", "UOM" };
        for (var c = 0; c < fixedHeads.Length; c++) ws.Cell(1, c + 2).Value = fixedHeads[c];
        var col = 7;
        foreach (var o in report.Orders)
        {
            ws.Cell(1, col).Value = o.Number + " (" + o.Day.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture) + ")";
            ws.Cell(2, col).Value = "order"; ws.Cell(2, col + 1).Value = "sending"; ws.Cell(2, col + 2).Value = "receiving"; ws.Cell(2, col + 3).Value = "Variance";
            col += 4;
        }
        ws.Cell(1, col).Value = "total";
        ws.Cell(2, col).Value = "total order"; ws.Cell(2, col + 1).Value = "total sending"; ws.Cell(2, col + 2).Value = "total received"; ws.Cell(2, col + 3).Value = "total variance";
        ws.Range(1, 2, 2, col + 3).Style.Font.Bold = true;
        ws.Cell(1, col + 5).Value = report.BranchName + " · " + month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

        var r = 3;
        string? section = null;
        foreach (var x in report.Rows)
        {
            if (x.SectionName != section)
            {
                section = x.SectionName;
                ws.Cell(r, 4).Value = section;
                ws.Cell(r, 4).Style.Font.Bold = true;
                r++;
            }
            ws.Cell(r, 2).Value = x.No;
            ws.Cell(r, 3).Value = x.ErpCode ?? "";
            ws.Cell(r, 4).Value = x.Name;
            ws.Cell(r, 5).Value = InventoryText.Category(x.Category);
            ws.Cell(r, 6).Value = x.UomText;
            var c = 7;
            foreach (var o in report.Orders)
            {
                if (x.Cells.TryGetValue(o.RequestId, out var cell))
                {
                    Num(ws, r, c, cell.Ordered);
                    if (cell.Sent is decimal s) Num(ws, r, c + 1, s);
                    if (cell.Received is decimal rc) Num(ws, r, c + 2, rc);
                    if (cell.Variance is decimal v) Num(ws, r, c + 3, v);
                }
                c += 4;
            }
            Num(ws, r, c, x.TotalOrdered); Num(ws, r, c + 1, x.TotalSent); Num(ws, r, c + 2, x.TotalReceived); Num(ws, r, c + 3, x.TotalVariance);
            r++;
        }
        ws.Columns(2, col + 3).AdjustToContents(1, Math.Min(r, 400));
        return Save(wb);
    }

    private static void Num(IXLWorksheet ws, int r, int c, decimal v)
    {
        ws.Cell(r, c).Value = v; // General format — «5», «1.5» (a "0.###" format would print «5.»)
    }

    private static byte[] Save(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
