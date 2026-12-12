using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Application.Menu;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services;

public interface IBranchInventoryService
{
    /// <summary>Branches the user may open «جرد اليوم» for (ViewBranchInventory ∪ EnterBranchInventory), by name.</summary>
    Task<List<OptionItem>> SheetBranchesAsync(ClaimsPrincipal user, CancellationToken ct);

    /// <summary>The sheet of one branch/day. Null = the branch is outside the user's scope (403).</summary>
    Task<BranchInventorySheetViewModel?> BuildSheetAsync(ClaimsPrincipal user, int branchId, DateOnly date, CancellationToken ct);

    /// <summary>One per-row draft save (AJAX). Status 200 / 400 / 403 / 404 / 409.</summary>
    Task<(int Status, BranchInventorySaveResult Result)> SaveEntryAsync(ClaimsPrincipal user, BranchInventoryEntryInput input, CancellationToken ct);

    /// <summary>2026-12-01: <paramref name="confirmNotComputed"/> = the «تأكيد» for recipe ingredients that can't be computed («غير محسوب»).</summary>
    Task<StockResult> CloseAsync(ClaimsPrincipal user, int branchId, DateOnly date, bool confirmUncounted, bool confirmNotComputed, CancellationToken ct);
    Task<StockResult> ReopenAsync(ClaimsPrincipal user, int branchId, DateOnly date, string? reason, CancellationToken ct);

    /// <summary>The current business day (the Sales rule).</summary>
    DateOnly BusinessToday();
}

/// <summary>
/// 2026-11-28: Inventory phase 2 — «جرد اليوم» (branch daily inventory): THE only place a day's draft, close and reopen
/// happen. Formula = Application/Inventory/BranchInventoryFormula; day rules = BranchInventoryRules; auto-fed columns =
/// BranchInventoryQueries.FeedAsync; stock only through IStockLedgerService; transfers only through IStockTransferService.
/// Permission + branch scope per key (IOrgScopeService, never a role): view = ViewBranchInventory ∪ EnterBranchInventory,
/// type / close = EnterBranchInventory, reopen = UnlockBranchInventoryDay + the branch in ViewBranchInventory scope.
///
/// CLOSE (one Serializable transaction): validate every row (BranchInventoryFormula.CloseIssues) → (re)send one transfer
/// per target branch → post the sales, four wastages, TransferOut and a CountAdjustment (Counted − Closing) for counted
/// items, all with BusinessDate = the day and BranchInventoryDayId → write the snapshot on every row with activity →
/// Status Closed. Uncounted items never block; the close needs an explicit «تأكيد» when there are any.
///
/// REOPEN (one Serializable transaction): only the branch's latest closed day, and not when a transfer it sent was already
/// confirmed. The day goes back to Open FIRST (so the ledger keeps the reversals on that day), then every movement the
/// close posted gets a linked reversal (same Type, opposite sign, ReversalOfId), the day's pending transfers are
/// Cancelled, the snapshot is cleared and a reopen log row is written. The next close posts everything again.
/// </summary>
public class BranchInventoryService : IBranchInventoryService
{
    private readonly IApplicationDbContext _context;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IStockLedgerService _ledger;
    private readonly IStockTransferService _transfers;
    private readonly IStockRequestService _requests;
    private readonly UserManager<ApplicationUser> _users;
    private readonly SalesOptions _salesOptions;
    private readonly ILogger<BranchInventoryService> _logger;
    private readonly IRecipeConsumptionService _recipes;
    private readonly BranchAudit.Application.Pos.Contracts.IPosConsumptionSource _pos;

    public BranchInventoryService(IApplicationDbContext context, IAuthorizationService authorization, IOrgScopeService scope,
        IStockLedgerService ledger, IStockTransferService transfers, IStockRequestService requests, UserManager<ApplicationUser> users,
        IOptions<SalesOptions> salesOptions, ILogger<BranchInventoryService> logger, IRecipeConsumptionService recipes,
        BranchAudit.Application.Pos.Contracts.IPosConsumptionSource pos)
    {
        _context = context;
        _authorization = authorization;
        _scope = scope;
        _ledger = ledger;
        _transfers = transfers;
        _requests = requests;
        _users = users;
        _salesOptions = salesOptions.Value;
        _logger = logger;
        _recipes = recipes;
        _pos = pos;
    }

    private int Cutoff => _salesOptions.NightShiftCutoffHour;
    public DateOnly BusinessToday() => SalesBusinessDay.For(BranchAudit.Domain.Common.AppClock.Now, Cutoff);

    private static string UserIdOf(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    private async Task<bool> CoversAsync(ClaimsPrincipal user, string key, int branchId) =>
        (await _authorization.AuthorizeAsync(user, key)).Succeeded && (await _scope.ScopeAsync(user, key)).AllowsBranch(branchId);

    public async Task<List<OptionItem>> SheetBranchesAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var enter = await _requests.BranchesForAsync(user, Policies.EnterBranchInventory, ct);
        var view = await _requests.BranchesForAsync(user, Policies.ViewBranchInventory, ct);
        // the branches the user types for come first (a BM's own branch is the default)
        return enter.Concat(view.Where(v => enter.All(e => e.Id != v.Id))).ToList();
    }

    // ===================================================================== the sheet

    public async Task<BranchInventorySheetViewModel?> BuildSheetAsync(ClaimsPrincipal user, int branchId, DateOnly date, CancellationToken ct)
    {
        var canEnter = await CoversAsync(user, Policies.EnterBranchInventory, branchId);
        var canView = canEnter || await CoversAsync(user, Policies.ViewBranchInventory, branchId);
        if (!canView)
            return null;
        var branch = await _context.Branches.AsNoTracking().Where(b => b.Id == branchId).Select(b => new { b.Name, b.NameEn }).FirstOrDefaultAsync(ct);
        if (branch is null)
            return null;

        var today = BusinessToday();
        var day = await _context.BranchInventoryDays.AsNoTracking().Include(d => d.Entries).Include(d => d.Reopens)
            .FirstOrDefaultAsync(d => d.BranchId == branchId && d.BusinessDate == date, ct);
        var status = day?.Status ?? BranchInventoryDayStatus.Open;
        var closed = status == BranchInventoryDayStatus.Closed;
        var latestClosed = await BranchInventoryQueries.LatestClosedAsync(_context, branchId, ct);

        var vm = new BranchInventorySheetViewModel
        {
            BranchId = branchId,
            BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
            Branches = await SheetBranchesAsync(user, ct),
            Date = date,
            BusinessToday = today,
            DayExists = day is not null,
            Status = status,
            ClosedAt = day?.ClosedAt,
            OpenPastDays = await BranchInventoryQueries.OpenDaysBeforeAsync(_context, branchId, today, ct)
        };

        // who may do what (the server re-checks on every POST)
        var editIssue = EditIssue(status, date, today, latestClosed);
        vm.CanEdit = canEnter && editIssue is null;
        if (vm.CanEdit)
        {
            var firstOpen = await BranchInventoryQueries.FirstOpenDayAsync(_context, branchId, date, ct);
            vm.CanClose = BranchInventoryRules.CanClose(status, date, firstOpen);
            if (!vm.CanClose && firstOpen is DateOnly f)
                vm.CloseBlockedReason = UiText.T("لازم تقفل يوم {0} الأول — الأيام بتتقفل بالترتيب.", InventoryText.Date(f));
        }
        if (closed && await CoversAsync(user, Policies.UnlockBranchInventoryDay, branchId) && await CoversAsync(user, Policies.ViewBranchInventory, branchId))
        {
            var confirmed = day is not null && await _transfers.AnyConfirmedForDayAsync(day.Id, ct);
            vm.CanReopen = BranchInventoryRules.CanReopen(status, date, latestClosed, confirmed);
            if (!vm.CanReopen)
                vm.ReopenBlockedReason = confirmed
                    ? UiText.T("مينفعش يتفتح: فيه تحويل من اليوم ده الفرع التاني أكّد استلامه.")
                    : UiText.T("بيتفتح آخر يوم متقفل بس ({0}).", latestClosed is DateOnly lc ? InventoryText.Date(lc) : "—");
        }

        var names = await NamesAsync(new[] { day?.ClosedBy }.Concat(day?.Reopens.Select(r => r.ReopenedBy) ?? Enumerable.Empty<string>()), ct);
        vm.ClosedByName = day?.ClosedBy is string cb ? names.GetValueOrDefault(cb) : null;
        vm.Reopens = day?.Reopens.OrderByDescending(r => r.ReopenedAt)
            .Select(r => new ReopenLogRow(names.GetValueOrDefault(r.ReopenedBy) ?? "", InventoryText.When(r.ReopenedAt), r.Reason)).ToList() ?? new();

        // rows: every active item (+ any item already on the day), grouped by section like the workbook
        var entries = day?.Entries.ToDictionary(e => e.ItemId) ?? new Dictionary<int, BranchInventoryEntry>();
        var feed = closed ? new Dictionary<int, BranchDayFeed>() : await BranchInventoryQueries.FeedAsync(_context, branchId, date, Cutoff, ct);
        // 2026-12-01 (phase 4): «مبيعات الوصفات» — live from the POS while open; a closed day shows its frozen snapshot (+ the
        // breakdown of the orders it consumed)
        var consumption = closed
            ? (day is null ? DayConsumption.Empty : await _recipes.ForClosedDayAsync(day.Id, ct))
            : await _recipes.ForOpenDayAsync(branchId, date, ct);
        var recipeLive = consumption.StockByItem();
        var recipeItems = consumption.Items.ToDictionary(i => i.ItemId);
        var extraIds = entries.Keys.Concat(feed.Keys).Concat(closed ? Enumerable.Empty<int>() : recipeItems.Keys).ToHashSet();
        var items = await _context.InventoryItems.AsNoTracking().Include(i => i.Section)
            .Where(i => (i.IsActive && i.Section.IsActive) || extraIds.Contains(i.Id))
            .OrderBy(i => i.Section.SortOrder).ThenBy(i => i.SectionId).ThenBy(i => i.SortOrder).ThenBy(i => i.Id)
            .ToListAsync(ct);
        var targets = await _context.Branches.AsNoTracking().Where(b => b.IsActive && b.Id != branchId).OrderBy(b => b.Name)
            .Select(b => new { b.Id, b.Name, b.NameEn }).ToListAsync(ct);
        vm.TransferTargets = targets.Select(t => new OptionItem(t.Id, UiLanguage.Pick(t.Name, t.NameEn))).ToList();
        var targetNames = vm.TransferTargets.ToDictionary(t => t.Id, t => t.Label);

        foreach (var item in items)
        {
            entries.TryGetValue(item.Id, out var e);
            if (closed && e is null)
                continue; // a closed day shows exactly its snapshot rows
            var row = new BranchInventoryRow
            {
                ItemId = item.Id, SectionId = item.SectionId, SectionName = InventoryText.SectionName(item.Section),
                Name = InventoryText.ItemName(item), ErpCode = item.ErpCode, UomText = item.UomText, IsActive = item.IsActive,
                Sales = e?.Sales ?? 0, WastageOverStock = e?.WastageOverStock ?? 0, WastageOverProduction = e?.WastageOverProduction ?? 0,
                ExternalDamage = e?.ExternalDamage ?? 0, InternalDamage = e?.InternalDamage ?? 0, TransferQty = e?.TransferQty ?? 0,
                TransferToBranchId = e?.TransferToBranchId, Counted = e?.CountedQty, WastageReason = e?.WastageReason, Note = e?.Note,
                NegativeConfirmed = e?.NegativeConfirmed ?? false
            };
            row.TransferToBranchName = row.TransferToBranchId is int tb ? targetNames.GetValueOrDefault(tb) ?? "#" + tb : null;
            if (closed)
            {
                row.Opening = e!.SnapOpening ?? 0; row.Ordered = e.SnapOrdered ?? 0; row.Received = e.SnapReceived ?? 0;
                row.TransferIn = e.SnapTransferIn ?? 0; row.Closing = e.SnapClosing ?? 0; row.Variance = e.SnapVariance;
                row.SalesFromRecipes = e.SalesFromRecipes ?? 0; // null = a day closed before phase 4 → 0, unchanged
            }
            else
            {
                var f = feed.GetValueOrDefault(item.Id) ?? new BranchDayFeed(0, 0, 0, 0);
                row.SalesFromRecipes = RecipeSales(recipeLive, item.Id);
                var fig = BranchInventoryFormula.Compute(f.Opening, f.Ordered, f.Received, f.TransferIn, DraftOf(row), row.SalesFromRecipes);
                row.Opening = f.Opening; row.Ordered = f.Ordered; row.Received = f.Received; row.TransferIn = f.TransferIn;
                row.Closing = fig.Closing; row.Variance = fig.Variance;
            }
            if (recipeItems.TryGetValue(item.Id, out var ci))
                row.RecipeSources = ci.Sources.Select(s => new RecipeSourceView(s.ProductName, s.SizeName, s.Quantity,
                    InventoryText.Qty(s.RecipeQuantity) + " " + (item.RecipeUnit ?? ""), s.UsedCurrentRecipe)).ToList();
            row.HasActivity = row.Opening != 0 || row.Ordered != 0 || row.Received != 0 || row.Sales != 0 || row.SalesFromRecipes != 0
                || row.TotalWastage != 0 || row.TransferQty != 0 || row.Counted is not null || row.Closing != 0;
            vm.Rows.Add(row);
        }

        vm.Sections = vm.Rows.GroupBy(r => r.SectionId).Select(g => new OptionItem(g.Key, g.First().SectionName)).ToList();
        vm.CountedItems = vm.Rows.Count(r => r.Counted is not null);
        vm.VarianceItems = vm.Rows.Count(r => r.Variance is decimal v && v != 0);
        vm.UncountedWithActivity = vm.Rows.Count(r => r.HasActivity && r.Counted is null);
        vm.TotalWastage = vm.Rows.Sum(r => r.TotalWastage);
        vm.PosSoldLines = consumption.SoldLines;
        vm.PosLinesWithoutRecipe = consumption.LinesWithoutRecipe;
        vm.UsedCurrentRecipe = consumption.Items.Any(i => i.UsedCurrentRecipe);
        if (!closed)
            vm.RecipeNotComputed = await NotComputedAsync(consumption, ct);
        return vm;
    }

    /// <summary>2026-12-01 (phase 4): the recipe sales of an item for the formula — computed items only; a net NEGATIVE
    /// (more refunds than sales that day) counts as 0 (the ledger can't post a positive sale; documented in pos.md).</summary>
    private static decimal RecipeSales(Dictionary<int, decimal> byItem, int itemId) =>
        byItem.TryGetValue(itemId, out var q) && q > 0 ? q : 0m;

    /// <summary>«غير محسوب»: recipe ingredients without a confirmed unit bridge / inactive, with the products that need them.</summary>
    private async Task<List<RecipeProblemView>> NotComputedAsync(DayConsumption consumption, CancellationToken ct)
    {
        var bad = consumption.NotComputed.ToList();
        if (bad.Count == 0)
            return new();
        var ids = bad.Select(b => b.ItemId).ToList();
        var names = await _context.InventoryItems.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => InventoryText.ItemName(i), ct);
        return bad.Select(b => new RecipeProblemView(b.ItemId, names.GetValueOrDefault(b.ItemId) ?? "#" + b.ItemId,
            b.Problem == RecipeConsumption.ProblemNoBridge ? UiText.T("مفيش وحدة وصفة مؤكدة للصنف")
                : b.Problem == RecipeConsumption.ProblemInactive ? UiText.T("الصنف متوقف") : UiText.T("الصنف مش موجود"),
            string.Join("، ", b.Sources.Select(s => s.ProductName).Distinct()))).ToList();
    }

    /// <summary>Why the day can't be typed on (null = it can): closed, future, or not after the latest closed day.</summary>
    private static string? EditIssue(BranchInventoryDayStatus status, DateOnly date, DateOnly today, DateOnly? latestClosed)
    {
        if (!BranchInventoryRules.CanEdit(status))
            return UiText.T("اليوم ده متقفل — للعرض بس.");
        if (!BranchInventoryRules.IsNotFuture(date, today))
            return UiText.T("مينفعش تجرد يوم لسه ماجاش.");
        if (latestClosed is DateOnly lc && date <= lc)
            return UiText.T("اليوم ده قبل آخر يوم متقفل ({0}) — مينفعش يتجرد.", InventoryText.Date(lc));
        return null;
    }

    private static BranchInventoryDraft DraftOf(BranchInventoryRow r) => new(r.Sales, r.WastageOverStock, r.WastageOverProduction,
        r.ExternalDamage, r.InternalDamage, r.TransferQty, r.TransferToBranchId, r.Counted, r.WastageReason, r.NegativeConfirmed);

    private static BranchInventoryDraft DraftOf(BranchInventoryEntry? e) => e is null
        ? new BranchInventoryDraft(0, 0, 0, 0, 0, 0, null, null, null, false)
        : new(e.Sales, e.WastageOverStock, e.WastageOverProduction, e.ExternalDamage, e.InternalDamage, e.TransferQty,
            e.TransferToBranchId, e.CountedQty, e.WastageReason, e.NegativeConfirmed);

    // ===================================================================== per-row draft save

    public async Task<(int Status, BranchInventorySaveResult Result)> SaveEntryAsync(ClaimsPrincipal user, BranchInventoryEntryInput input, CancellationToken ct)
    {
        static (int, BranchInventorySaveResult) Fail(int status, string error) => (status, new BranchInventorySaveResult(false, error, 0, null, new(), ""));

        if (!await CoversAsync(user, Policies.EnterBranchInventory, input.BranchId))
            return Fail(403, UiText.T("الفرع ده مش في نطاقك."));
        var today = BusinessToday();
        var day = await _context.BranchInventoryDays.FirstOrDefaultAsync(d => d.BranchId == input.BranchId && d.BusinessDate == input.Date, ct);
        var latestClosed = await BranchInventoryQueries.LatestClosedAsync(_context, input.BranchId, ct);
        if (EditIssue(day?.Status ?? BranchInventoryDayStatus.Open, input.Date, today, latestClosed) is string issue)
            return Fail(400, issue);

        var item = await _context.InventoryItems.AsNoTracking().Where(i => i.Id == input.ItemId).Select(i => new { i.Id, i.IsActive }).FirstOrDefaultAsync(ct);
        if (item is null)
            return Fail(404, UiText.T("الصنف مش موجود."));
        var entry = day is null ? null : await _context.BranchInventoryEntries.FirstOrDefaultAsync(e => e.DayId == day.Id && e.ItemId == input.ItemId, ct);
        if (!item.IsActive && entry is null)
            return Fail(400, UiText.T("الصنف ده متوقف."));

        var draft = new BranchInventoryDraft(input.Sales ?? 0, input.WastageOverStock ?? 0, input.WastageOverProduction ?? 0,
            input.ExternalDamage ?? 0, input.InternalDamage ?? 0, input.TransferQty ?? 0, input.TransferToBranchId, input.CountedQty,
            Clean(input.WastageReason), input.NegativeConfirmed);
        if (!BranchInventoryRules.IsValidDraft(draft))
            return Fail(400, UiText.T("الكميات لازم تكون أرقام موجبة (لحد 3 أرقام عشرية)."));
        if (draft.WastageReason?.Length > BranchInventoryRules.MaxReasonLength)
            return Fail(400, UiText.T("سبب الهالك أطول من {0} حرف.", BranchInventoryRules.MaxReasonLength));
        var note = Clean(input.Note);
        if (note?.Length > BranchInventoryRules.MaxNoteLength)
            return Fail(400, UiText.T("الملاحظة أطول من {0} حرف.", BranchInventoryRules.MaxNoteLength));
        if (draft.TransferToBranchId is int target)
        {
            if (target == input.BranchId)
                return Fail(400, UiText.T("مينفعش تحوّل لنفس الفرع."));
            if (!await _context.Branches.AnyAsync(b => b.Id == target && b.IsActive, ct))
                return Fail(400, UiText.T("الفرع المستلم للتحويل مش موجود."));
        }

        var userId = UserIdOf(user);
        var now = DateTime.UtcNow;
        try
        {
            if (day is null)
            {
                day = new BranchInventoryDay { BranchId = input.BranchId, BusinessDate = input.Date, CreatedAt = now, CreatedBy = userId };
                _context.BranchInventoryDays.Add(day);
            }
            if (entry is null)
            {
                entry = new BranchInventoryEntry { Day = day, ItemId = input.ItemId };
                _context.BranchInventoryEntries.Add(entry);
            }
            entry.Sales = draft.Sales;
            entry.SalesSource = BranchSalesSource.Manual;
            entry.WastageOverStock = draft.WastageOverStock;
            entry.WastageOverProduction = draft.WastageOverProduction;
            entry.ExternalDamage = draft.ExternalDamage;
            entry.InternalDamage = draft.InternalDamage;
            entry.TransferQty = draft.Transfer;
            entry.TransferToBranchId = draft.TransferToBranchId;
            entry.CountedQty = draft.Counted;
            entry.WastageReason = draft.WastageReason;
            entry.Note = note;
            entry.NegativeConfirmed = draft.NegativeConfirmed;
            entry.UpdatedAt = now;
            entry.UpdatedBy = userId;
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // two first saves of the same day / row at once (unique index) — the page retries
            _logger.LogWarning(ex, "Branch inventory save conflict (branch {BranchId}, {Date}, item {ItemId})", input.BranchId, input.Date, input.ItemId);
            return Fail(409, UiText.T("حصل تعارض في الحفظ — جرّب تاني."));
        }

        var feed = (await BranchInventoryQueries.FeedAsync(_context, input.BranchId, input.Date, Cutoff, ct)).GetValueOrDefault(input.ItemId)
            ?? new BranchDayFeed(0, 0, 0, 0);
        var recipe = RecipeSales((await _recipes.ForOpenDayAsync(input.BranchId, input.Date, ct)).StockByItem(), input.ItemId);
        var fig = BranchInventoryFormula.Compute(feed.Opening, feed.Ordered, feed.Received, feed.TransferIn, draft, recipe);
        var warnings = BranchInventoryFormula.CloseIssues(draft, fig.Closing, input.BranchId).Select(InventoryText.RowIssue).ToList();
        return (200, new BranchInventorySaveResult(true, null, fig.Closing, fig.Variance, warnings, InventoryText.When(now)));
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ===================================================================== close

    public async Task<StockResult> CloseAsync(ClaimsPrincipal user, int branchId, DateOnly date, bool confirmUncounted, bool confirmNotComputed, CancellationToken ct)
    {
        if (!await CoversAsync(user, Policies.EnterBranchInventory, branchId))
            return StockResult.Forbidden();
        var userId = UserIdOf(user);
        var today = BusinessToday();
        var now = DateTime.UtcNow;
        Dictionary<int, StockTransfer> sent;
        var posWithoutRecipes = false; // 2026-12-01: paid POS orders but no recipe sales at all → a warning in the message

        await using (var tx = await _ledger.BeginAsync(ct))
        {
            var day = await _context.BranchInventoryDays.Include(d => d.Entries)
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.BusinessDate == date, ct);
            var latestClosed = await BranchInventoryQueries.LatestClosedAsync(_context, branchId, ct);
            if (EditIssue(day?.Status ?? BranchInventoryDayStatus.Open, date, today, latestClosed) is string issue)
                return StockResult.NotAllowed(issue);
            var firstOpen = await BranchInventoryQueries.FirstOpenDayAsync(_context, branchId, date, ct);
            if (!BranchInventoryRules.CanClose(day?.Status ?? BranchInventoryDayStatus.Open, date, firstOpen))
                return StockResult.NotAllowed(UiText.T("لازم تقفل يوم {0} الأول — الأيام بتتقفل بالترتيب.", InventoryText.Date(firstOpen!.Value)));

            if (day is null)
            {
                day = new BranchInventoryDay { BranchId = branchId, BusinessDate = date, CreatedAt = now, CreatedBy = userId };
                _context.BranchInventoryDays.Add(day);
            }

            // the auto-fed columns, read inside the Serializable transaction (a receipt at the same moment waits)
            var feed = await BranchInventoryQueries.FeedAsync(_context, branchId, date, Cutoff, ct);
            // 2026-12-01 (phase 4): what this close consumes from the POS (every not-yet-consumed paid order with
            // BusinessDate ≤ the day — read inside the Serializable transaction, then claimed below)
            var consumption = await _recipes.ForCloseAsync(branchId, date, ct);
            var recipeByItem = consumption.StockByItem();
            posWithoutRecipes = consumption.SoldLines > 0 && recipeByItem.Values.All(q => q <= 0);
            var entries = day.Entries.ToDictionary(e => e.ItemId);
            var itemIds = entries.Keys.Union(feed.Keys).Union(recipeByItem.Keys).ToList();
            var items = await _context.InventoryItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);

            var errors = new List<string>();
            var figures = new Dictionary<int, BranchInventoryFigures>();
            foreach (var itemId in itemIds)
            {
                entries.TryGetValue(itemId, out var e);
                var draft = DraftOf(e);
                var f = feed.GetValueOrDefault(itemId) ?? new BranchDayFeed(0, 0, 0, 0);
                var fig = BranchInventoryFormula.Compute(f.Opening, f.Ordered, f.Received, f.TransferIn, draft, RecipeSales(recipeByItem, itemId));
                foreach (var problem in BranchInventoryFormula.CloseIssues(draft, fig.Closing, branchId))
                    errors.Add(UiText.T("«{0}»: {1}", items.TryGetValue(itemId, out var it) ? InventoryText.ItemName(it) : "#" + itemId, InventoryText.RowIssue(problem)));
                var active = fig.Opening != 0 || fig.Ordered != 0 || fig.Received != 0 || fig.Sales != 0 || fig.SalesFromRecipes != 0
                    || fig.TotalWastage != 0 || fig.Transfer != 0 || fig.Counted is not null || fig.Closing != 0;
                if (active)
                    figures[itemId] = fig;
            }
            if (errors.Count > 0)
                return StockResult.Invalid(errors);

            var uncounted = figures.Values.Count(f => f.Counted is null);
            if (uncounted > 0 && !confirmUncounted)
                return StockResult.NotAllowed(UiText.T("فيه {0} صنف ماتجردش — علّم «تأكيد التقفيل» وقفّل تاني.", uncounted));
            // «غير محسوب» recipe ingredients never block, but need their own «تأكيد» (they are NOT deducted)
            var notComputed = consumption.NotComputed.Count();
            if (notComputed > 0 && !confirmNotComputed)
                return StockResult.NotAllowed(UiText.T("فيه {0} مكوّن من مبيعات نقطة البيع «غير محسوب» (مالوش وحدة وصفة مؤكدة) ومش هيتخصم — علّم «تأكيد المكونات غير المحسوبة» وقفّل تاني.", notComputed));

            try
            {
                if (day.Id == 0)
                    await _context.SaveChangesAsync(ct);

                // one transfer per target branch, (re)sent before the TransferOut postings so each carries its id
                var byTarget = entries.Values.Where(e => e.TransferQty > 0 && e.TransferToBranchId is not null)
                    .GroupBy(e => e.TransferToBranchId!.Value)
                    .ToDictionary(g => g.Key, g => g.ToDictionary(e => e.ItemId, e => e.TransferQty));
                sent = await _transfers.SendFromDayAsync(day, byTarget, userId, ct);

                var location = await _ledger.BranchLocationIdAsync(branchId, ct);
                var postings = new List<StockPosting>();
                foreach (var (itemId, fig) in figures)
                {
                    entries.TryGetValue(itemId, out var e);
                    var draft = DraftOf(e);
                    foreach (var (type, qty) in BranchInventoryRules.Outflows(draft))
                        if (qty > 0)
                            postings.Add(new StockPosting(itemId, location, -qty, type,
                                Note: type == StockMovementType.BranchSale || type == StockMovementType.TransferOut ? null : draft.WastageReason,
                                BusinessDate: date, BranchInventoryDayId: day.Id,
                                StockTransferId: type == StockMovementType.TransferOut ? sent[draft.TransferToBranchId!.Value].Id : null,
                                Reference: type == StockMovementType.TransferOut ? sent[draft.TransferToBranchId!.Value].Number : null));
                    // 2026-12-01 (phase 4): ONE BranchSale for the recipe sales (separate from the direct one), Reference «POS»
                    if (fig.SalesFromRecipes > 0)
                        postings.Add(new StockPosting(itemId, location, -fig.SalesFromRecipes, StockMovementType.BranchSale,
                            Note: "مبيعات الوصفات (نقطة البيع)", Reference: "POS", BusinessDate: date, BranchInventoryDayId: day.Id));
                    if (fig.Counted is decimal counted && BranchInventoryFormula.CountAdjustment(counted, fig.Closing) is var adj && adj != 0)
                        postings.Add(new StockPosting(itemId, location, adj, StockMovementType.CountAdjustment,
                            Note: "جرد اليوم: الفعلي " + InventoryText.Qty(counted) + " / الدفتري " + InventoryText.Qty(fig.Closing),
                            BusinessDate: date, BranchInventoryDayId: day.Id));
                }
                await _ledger.PostAsync(postings, userId, ct);

                // the snapshot
                foreach (var (itemId, fig) in figures)
                {
                    if (!entries.TryGetValue(itemId, out var e))
                    {
                        e = new BranchInventoryEntry { DayId = day.Id, ItemId = itemId, UpdatedAt = now, UpdatedBy = userId };
                        day.Entries.Add(e);
                    }
                    e.SnapOpening = fig.Opening;
                    e.SnapOrdered = fig.Ordered;
                    e.SnapReceived = fig.Received;
                    e.SnapTransferIn = fig.TransferIn;
                    e.SnapClosing = fig.Closing;
                    e.SnapVariance = fig.Variance;
                    e.SalesFromRecipes = fig.SalesFromRecipes == 0 ? null : fig.SalesFromRecipes;
                    e.SalesSource = fig.SalesFromRecipes > 0 ? BranchSalesSource.Recipe : BranchSalesSource.Manual;
                }
                // the POS orders read above are now consumed by this day (a reopen releases them)
                await _pos.ClaimAsync(branchId, date, day.Id, ct);
                // rows typed but without any activity (all zero) are dropped — the snapshot = rows with something on them
                foreach (var empty in day.Entries.Where(e => !figures.ContainsKey(e.ItemId)).ToList())
                {
                    day.Entries.Remove(empty);
                    _context.BranchInventoryEntries.Remove(empty);
                }
                day.Status = BranchInventoryDayStatus.Closed;
                day.ClosedAt = now;
                day.ClosedBy = userId;
                day.UncountedAtClose = uncounted;
                day.UpdatedAt = now;
                day.UpdatedBy = userId;
                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (InsufficientStockException ex)
            {
                await tx.RollbackAsync(CancellationToken.None);
                var name = items.TryGetValue(ex.ItemId, out var it) ? InventoryText.ItemName(it) : "#" + ex.ItemId;
                return StockResult.Invalid(new() { UiText.T("رصيد «{0}» هيبقى بالسالب — راجع المبيعات والهالك أو سجّل الجرد الفعلي.", name) });
            }
            catch (Exception ex) when (ex is DbUpdateException || IsDeadlock(ex))
            {
                _logger.LogWarning(ex, "Branch inventory close conflict (branch {BranchId}, {Date})", branchId, date);
                return StockResult.Conflict();
            }
        }

        await _transfers.NotifySentAsync(sent.Values, userId, ct);
        return StockResult.Done(branchId, posWithoutRecipes
            ? UiText.T("تم تقفيل جرد يوم {0} — تنبيه: فيه مبيعات من نقطة البيع بس مفيش مكونات اتخصمت (مفيش وصفات أو وحدات وصفة مؤكدة).", InventoryText.Date(date))
            : UiText.T("تم تقفيل جرد يوم {0}.", InventoryText.Date(date)));
    }

    // ===================================================================== reopen

    public async Task<StockResult> ReopenAsync(ClaimsPrincipal user, int branchId, DateOnly date, string? reason, CancellationToken ct)
    {
        if (!await CoversAsync(user, Policies.UnlockBranchInventoryDay, branchId) || !await CoversAsync(user, Policies.ViewBranchInventory, branchId))
            return StockResult.Forbidden();
        reason = Clean(reason);
        if (reason is null)
            return StockResult.Invalid(new() { UiText.T("سبب فتح اليوم مطلوب.") });
        if (reason.Length > BranchInventoryRules.MaxReasonLength)
            return StockResult.Invalid(new() { UiText.T("السبب أطول من {0} حرف.", BranchInventoryRules.MaxReasonLength) });
        var userId = UserIdOf(user);
        var now = DateTime.UtcNow;
        List<StockTransfer> cancelled;

        await using (var tx = await _ledger.BeginAsync(ct))
        {
            var day = await _context.BranchInventoryDays.Include(d => d.Entries)
                .FirstOrDefaultAsync(d => d.BranchId == branchId && d.BusinessDate == date, ct);
            if (day is null)
                return StockResult.NotFound();
            var latestClosed = await BranchInventoryQueries.LatestClosedAsync(_context, branchId, ct);
            var confirmed = await _transfers.AnyConfirmedForDayAsync(day.Id, ct);
            if (!BranchInventoryRules.CanReopen(day.Status, date, latestClosed, confirmed))
                return StockResult.NotAllowed(confirmed
                    ? UiText.T("مينفعش يتفتح: فيه تحويل من اليوم ده الفرع التاني أكّد استلامه.")
                    : UiText.T("بيتفتح آخر يوم متقفل بس."));

            try
            {
                // Open FIRST: the ledger then keeps the reversals on this day (a closed day would push them to the next one)
                day.Status = BranchInventoryDayStatus.Open;
                day.ClosedAt = null;
                day.ClosedBy = null;
                day.UpdatedAt = now;
                day.UpdatedBy = userId;
                day.Reopens.Add(new BranchInventoryDayReopen { ReopenedAt = now, ReopenedBy = userId, Reason = reason });
                foreach (var e in day.Entries)
                {
                    e.SnapOpening = e.SnapOrdered = e.SnapReceived = e.SnapTransferIn = e.SnapClosing = e.SnapVariance = null;
                    e.SalesFromRecipes = null; // 2026-12-01: recomputed at the next close
                    e.SalesSource = BranchSalesSource.Manual;
                }
                await _context.SaveChangesAsync(ct);

                var posted = await _context.StockMovements.AsNoTracking()
                    .Where(m => m.BranchInventoryDayId == day.Id && m.ReversalOfId == null
                        && !_context.StockMovements.Any(r => r.ReversalOfId == m.Id))
                    .ToListAsync(ct);
                await _ledger.PostAsync(posted.Select(m => new StockPosting(m.ItemId, m.LocationId, -m.Quantity, m.Type,
                    Note: "إلغاء بسبب فتح اليوم: " + reason, Reference: m.Reference, BusinessDate: date, BranchInventoryDayId: day.Id,
                    StockTransferId: m.StockTransferId, ReversalOfId: m.Id)).ToList(), userId, ct);

                cancelled = await _transfers.CancelForDayAsync(day.Id, userId, ct);
                // 2026-12-01 (phase 4): the POS orders this day consumed are free again (the reversals above already undid its
                // recipe BranchSale movements — they carry BranchInventoryDayId like every other close posting)
                await _pos.ReleaseAsync(day.Id, ct);
                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (InsufficientStockException ex)
            {
                await tx.RollbackAsync(CancellationToken.None);
                _logger.LogWarning(ex, "Reopen of branch {BranchId} {Date} would go negative", branchId, date);
                return StockResult.NotAllowed(UiText.T("مينفعش يتفتح: إلغاء حركات اليوم هيخلّي رصيد صنف بالسالب."));
            }
            catch (Exception ex) when (ex is DbUpdateException || IsDeadlock(ex))
            {
                _logger.LogWarning(ex, "Branch inventory reopen conflict (branch {BranchId}, {Date})", branchId, date);
                return StockResult.Conflict();
            }
        }

        await _transfers.NotifyCancelledAsync(cancelled, userId, ct);
        return StockResult.Done(branchId, UiText.T("تم فتح يوم {0} للتعديل — حركاته اتلغت لحد ما يتقفل تاني.", InventoryText.Date(date)));
    }

    // ===================================================================== helpers

    private static bool IsDeadlock(Exception ex) =>
        ex is Microsoft.Data.SqlClient.SqlException { Number: 1205 } || ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 1205 };

    private async Task<Dictionary<string, string>> NamesAsync(IEnumerable<string?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => i != null).Distinct().ToList();
        if (list.Count == 0) return new();
        return await _users.Users.AsNoTracking().Where(u => list.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email ?? "" : u.FullName, ct);
    }
}
