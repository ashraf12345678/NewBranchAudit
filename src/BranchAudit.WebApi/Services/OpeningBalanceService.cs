using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using ClosedXML.Excel;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public interface IOpeningBalanceService
{
    Task<OpeningBalanceViewModel> BuildAsync(int target, string? column, CancellationToken ct);

    /// <summary>Reads the workbook (sheet «01») and fills <paramref name="vm"/>.Preview + the protected Payload; errors → vm.ErrorMessages.</summary>
    Task PreviewAsync(OpeningBalanceViewModel vm, Stream xlsx, string fileName, CancellationToken ct);

    /// <summary>Posts the previewed rows as OpeningBalance movements. <paramref name="replaceReason"/> = replace items that
    /// already have an opening balance at this location (else they are skipped — re-applying never doubles the stock).</summary>
    Task<StockResult> ApplyAsync(ClaimsPrincipal user, int target, string? payload, string? replaceReason, CancellationToken ct);
}

/// <summary>
/// 2026-11-28: Inventory phase 2 — «الرصيد الافتتاحي»: one .xlsx upload in the SAME layout as the branch daily inventory
/// workbook (sheet «01», InventorySheetLayout; match by ERP code, else by the normalized name — ItemNames.Key), the Opening
/// (G) or Stock-On-Hand (K) column → preview (matched / unmatched / invalid) → apply as OpeningBalance movements through
/// IStockLedgerService. Target = the MAIN WAREHOUSE (replaces item-by-item count adjustments) or a BRANCH — a branch only
/// before its first closed «جرد اليوم» (refused after). Idempotent: an item that already has an OpeningBalance at that
/// location is skipped, unless the user explicitly replaces it with a reason (then the difference is posted, ±).
/// A branch's opening is dated on the branch's first inventory day (or today), so it is that day's Opening.
/// The previewed rows travel back to «تطبيق» in a time-limited protected payload (nothing is stored between the steps).
/// </summary>
public class OpeningBalanceService : IOpeningBalanceService
{
    public const string SheetName = InventoryImportService.SheetName;
    private static readonly TimeSpan PayloadLifetime = TimeSpan.FromHours(2);

    private readonly IApplicationDbContext _context;
    private readonly IStockLedgerService _ledger;
    private readonly ITimeLimitedDataProtector _protector;
    private readonly IBranchInventoryService _days;
    private readonly ILogger<OpeningBalanceService> _logger;

    public OpeningBalanceService(IApplicationDbContext context, IStockLedgerService ledger, IDataProtectionProvider protection,
        IBranchInventoryService days, ILogger<OpeningBalanceService> logger)
    {
        _context = context;
        _ledger = ledger;
        _protector = protection.CreateProtector("BranchAudit.OpeningBalances.v1").ToTimeLimitedDataProtector();
        _days = days;
        _logger = logger;
    }

    private sealed record PayloadRow(int ItemId, decimal Qty);
    private sealed record Payload(int Target, string Column, string FileName, List<PayloadRow> Rows);

    public async Task<OpeningBalanceViewModel> BuildAsync(int target, string? column, CancellationToken ct)
    {
        var english = UiLanguage.IsEnglish;
        var branches = await _context.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.Name)
            .Select(b => new OptionItem(b.Id, english && b.NameEn != null ? b.NameEn : b.Name)).ToListAsync(ct);
        var locked = (await _context.BranchInventoryDays.AsNoTracking().Where(d => d.Status == BranchInventoryDayStatus.Closed)
            .Select(d => d.BranchId).Distinct().ToListAsync(ct)).ToHashSet();
        var targets = new List<OptionItem> { new(0, UiText.T("المخزن الرئيسي")) };
        targets.AddRange(branches);
        return new OpeningBalanceViewModel
        {
            Target = targets.Any(t => t.Id == target) ? target : 0,
            Targets = targets,
            Column = column == "soh" ? "soh" : "opening",
            LockedBranches = locked
        };
    }

    public async Task PreviewAsync(OpeningBalanceViewModel vm, Stream xlsx, string fileName, CancellationToken ct)
    {
        if (vm.Target != 0 && vm.LockedBranches.Contains(vm.Target))
        {
            vm.ErrorMessages.Add(UiText.T("الفرع ده قفل أول يوم جرد خلاص — الرصيد الافتتاحي بيتسجل قبل أول يوم متقفل بس."));
            return;
        }

        var preview = new OpeningBalancePreview { TargetName = vm.Targets.First(t => t.Id == vm.Target).Label, FileName = fileName };
        var valueColumn = vm.Column == "soh" ? InventorySheetLayout.StockOnHandColumn : InventorySheetLayout.OpeningColumn;
        var items = await _context.InventoryItems.AsNoTracking().Where(i => i.IsActive)
            .Select(i => new { i.Id, i.ErpCode, i.Name, i.ImportedName }).ToListAsync(ct);
        var byErp = items.Where(i => i.ErpCode != null).GroupBy(i => i.ErpCode!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, int>();
        foreach (var i in items)
            foreach (var n in new[] { i.Name, i.ImportedName })
                if (!string.IsNullOrWhiteSpace(n))
                    byName.TryAdd(ItemNames.Key(n), i.Id);

        try
        {
            using var workbook = new XLWorkbook(xlsx);
            if (!workbook.TryGetWorksheet(SheetName, out var sheet))
            {
                vm.ErrorMessages.Add(UiText.T("الملف مفيهوش شيت «{0}» — ارفع ملف الجرد اليومي للفرع.", SheetName));
                return;
            }
            var seen = new HashSet<int>();
            var last = sheet.LastRowUsed()?.RowNumber() ?? 0;
            for (var r = 2; r <= last; r++)
            {
                var no = InventorySheetLayout.Text(sheet.Cell(r, InventorySheetLayout.NoColumn));
                var name = ItemNames.Clean(InventorySheetLayout.Text(sheet.Cell(r, InventorySheetLayout.NameColumn)));
                if (no.Length == 0 || !int.TryParse(no, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) || name.Length == 0)
                    continue; // section header / placeholder, like the item import
                var erp = InventorySheetLayout.Text(sheet.Cell(r, InventorySheetLayout.ErpColumn));
                var row = new OpeningBalancePreviewRow { Row = r, ErpCode = erp.Length == 0 ? null : erp, Name = name };

                string raw;
                try { raw = InventorySheetLayout.Text(sheet.Cell(r, valueColumn)); }
                catch (Exception) { raw = "#ERR"; } // a formula ClosedXML can't evaluate
                row.RawValue = raw;
                if (raw.Length == 0)
                    row.Quantity = 0;
                else if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var q) || !StockRequestRules.IsValidQuantity(q))
                {
                    row.Issue = UiText.T("مش رقم موجب صالح (لحد 3 أرقام عشرية)");
                    preview.Invalid.Add(row);
                    continue;
                }
                else
                    row.Quantity = q;

                row.ItemId = row.ErpCode is not null && byErp.TryGetValue(row.ErpCode, out var idByErp) ? idByErp
                    : byName.TryGetValue(ItemNames.Key(name), out var idByName) ? idByName : null;
                if (row.ItemId is null)
                {
                    if (row.Quantity != 0) // an unknown item with nothing in it is just noise
                        preview.Unmatched.Add(row);
                    continue;
                }
                if (!seen.Add(row.ItemId.Value))
                {
                    row.Issue = UiText.T("الصنف متكرر في الملف");
                    preview.Invalid.Add(row);
                    continue;
                }
                if (row.Quantity == 0)
                {
                    preview.ZeroRows++;
                    continue;
                }
                preview.Matched.Add(row);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogInformation(ex, "Opening balance upload could not be read");
            vm.ErrorMessages.Add(UiText.T("الملف مش Excel صالح (.xlsx) أو مقفول بكلمة سر."));
            return;
        }

        var locationId = await LocationIdAsync(vm.Target, create: false, ct);
        var existing = locationId is int loc ? await ExistingOpeningAsync(loc, ct) : new Dictionary<int, decimal>();
        foreach (var row in preview.Matched)
            if (existing.TryGetValue(row.ItemId!.Value, out var e))
                row.ExistingOpening = e;
        preview.AlreadyOpened = preview.Matched.Count(r => r.ExistingOpening is not null);

        vm.Preview = preview;
        if (preview.Matched.Count > 0)
            vm.Payload = _protector.Protect(JsonSerializer.Serialize(new Payload(vm.Target, vm.Column, fileName,
                preview.Matched.Select(r => new PayloadRow(r.ItemId!.Value, r.Quantity)).ToList())), PayloadLifetime);
    }

    public async Task<StockResult> ApplyAsync(ClaimsPrincipal user, int target, string? payload, string? replaceReason, CancellationToken ct)
    {
        Payload? data;
        try
        {
            data = string.IsNullOrEmpty(payload) ? null : JsonSerializer.Deserialize<Payload>(_protector.Unprotect(payload));
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException)
        {
            data = null;
        }
        if (data is null || data.Target != target)
            return StockResult.NotAllowed(UiText.T("المعاينة انتهت أو اتغيرت — ارفع الملف تاني."));
        replaceReason = string.IsNullOrWhiteSpace(replaceReason) ? null : replaceReason.Trim();
        if (replaceReason?.Length > BranchInventoryRules.MaxReasonLength)
            return StockResult.Invalid(new() { UiText.T("السبب أطول من {0} حرف.", BranchInventoryRules.MaxReasonLength) });

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        int posted = 0, replaced = 0, skipped = 0;
        await using var tx = await _ledger.BeginAsync(ct);
        try
        {
            DateOnly? date = null;
            if (target != 0)
            {
                if (!await _context.Branches.AnyAsync(b => b.Id == target && b.IsActive, ct))
                    return StockResult.NotFound();
                if (await BranchInventoryQueries.AnyClosedAsync(_context, target, ct))
                    return StockResult.NotAllowed(UiText.T("الفرع ده قفل أول يوم جرد خلاص — الرصيد الافتتاحي بيتسجل قبل أول يوم متقفل بس."));
                // the branch's first inventory day (or today) — so it is that day's Opening
                date = await BranchInventoryQueries.BranchStartAsync(_context, target, ct) ?? _days.BusinessToday();
            }
            var location = (await LocationIdAsync(target, create: true, ct))!.Value;
            var existing = await ExistingOpeningAsync(location, ct);

            var postings = new List<StockPosting>();
            foreach (var row in data.Rows)
            {
                if (existing.TryGetValue(row.ItemId, out var current))
                {
                    if (replaceReason is null) { skipped++; continue; }
                    var delta = row.Qty - current;
                    if (delta == 0) { skipped++; continue; }
                    postings.Add(new StockPosting(row.ItemId, location, delta, StockMovementType.OpeningBalance,
                        Note: "استبدال الرصيد الافتتاحي: " + replaceReason, Reference: Trim(data.FileName), BusinessDate: date));
                    replaced++;
                }
                else if (row.Qty > 0)
                {
                    postings.Add(new StockPosting(row.ItemId, location, row.Qty, StockMovementType.OpeningBalance,
                        Note: "رصيد افتتاحي من الشيت", Reference: Trim(data.FileName), BusinessDate: date));
                    posted++;
                }
            }
            if (postings.Count > 0)
            {
                await _ledger.PostAsync(postings, userId, ct);
                await _context.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        catch (InsufficientStockException ex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            var name = await _context.InventoryItems.AsNoTracking().Where(i => i.Id == ex.ItemId).Select(i => i.Name).FirstOrDefaultAsync(ct);
            return StockResult.Invalid(new() { UiText.T("استبدال رصيد «{0}» هيخلّي الرصيد بالسالب (اتصرف منه بعد الافتتاحي).", name ?? "#" + ex.ItemId) });
        }
        catch (Exception ex) when (ex is DbUpdateException || ex is Microsoft.Data.SqlClient.SqlException { Number: 1205 }
                                   || ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 1205 })
        {
            _logger.LogWarning(ex, "Opening balance apply conflict (target {Target})", target);
            return StockResult.Conflict();
        }

        return StockResult.Done(target, UiText.T("اتسجل رصيد افتتاحي لـ {0} صنف، اتستبدل {1}، واتساب {2} (ليهم رصيد افتتاحي قبل كده).", posted, replaced, skipped));
    }

    private static string? Trim(string? s) => s is null ? null : s.Length > 100 ? s[..100] : s;

    /// <summary>0 = the main warehouse; else the branch location (created on apply).</summary>
    private async Task<int?> LocationIdAsync(int target, bool create, CancellationToken ct)
    {
        if (target == 0)
            return await _ledger.MainWarehouseIdAsync(ct);
        return create ? await _ledger.BranchLocationIdAsync(target, ct) : await BranchInventoryQueries.BranchLocationIdAsync(_context, target, ct);
    }

    /// <summary>Net OpeningBalance per item already posted at the location (an item present = it has an opening).</summary>
    private Task<Dictionary<int, decimal>> ExistingOpeningAsync(int locationId, CancellationToken ct) =>
        _context.StockMovements.AsNoTracking().Where(m => m.LocationId == locationId && m.Type == StockMovementType.OpeningBalance)
            .GroupBy(m => m.ItemId).Select(g => new { g.Key, Qty = g.Sum(m => m.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
}
