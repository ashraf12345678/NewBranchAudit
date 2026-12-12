using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-21 (2026-10-24: shift grain): Sales («المبيعات») — EVERY sales number of the daily and summary pages comes
/// from here (KPIs, deltas, sections, charts, CSV). Never recompute a sales metric in a controller or a view. Rows are
/// always scoped through IBranchAccessService (a branch outside the caller's scope is simply never read).
/// Commission / net / average order = Application/Sales/SalesCommission; the commissions are the stored snapshots.
/// The data are SHIFT rows (one cashier each; a day = the sum of its shifts). Shift + cashier filters narrow every number;
/// a channel/app filter together with a payment filter has no number (SalesFilter.IsCrossed → «—»).
/// Summary = shifts of APPROVED days only (= the sum of the approved days); the daily page shows every shift of the day
/// (open or closed) with its status.
/// </summary>
public interface ISalesMetricsService
{
    /// <summary>The branches the caller may see, as (id, name, code), ordered by name.</summary>
    Task<List<SalesBranchOption>> BranchesAsync(CancellationToken ct = default);

    Task<SalesDailyData> DailyAsync(int branchId, SalesFilter filter, CancellationToken ct = default);

    Task<SalesSummaryData> SummaryAsync(IReadOnlyCollection<int> branchIds, SalesFilter filter, CancellationToken ct = default);

    /// <summary>User id → full name (cashiers, approvers).</summary>
    Task<Dictionary<string, string>> UserNamesAsync(IEnumerable<string> userIds, CancellationToken ct = default);

    /// <summary>% change from previous to current (null when there is nothing to compare).</summary>
    static decimal? Change(decimal? current, decimal? previous) =>
        current is decimal c && previous is decimal p && p != 0 ? Math.Round((c - p) / Math.Abs(p) * 100m, 1) : null;
}

// ======================================================================== result shapes

public sealed record SalesBranchOption(int Id, string Name, string? Code);

/// <summary>The KPI row. Null = «—» (that number does not exist for the current filters).</summary>
public sealed class SalesKpis
{
    public decimal? Gross { get; init; }
    public decimal? Commission { get; init; }
    public decimal? Net { get; init; }
    public int? Orders { get; init; }
    public decimal? AverageOrder { get; init; }
    public int? VoidCount { get; init; }
    public decimal? VoidAmount { get; init; }
    /// <summary>Delivery-app sales under the filter (the base of «x% من مبيعات التطبيقات»).</summary>
    public decimal? AppsSales { get; init; }
    public bool HasData { get; init; }
}

public sealed record SalesShareRow(string Key, string Label, string Tone, decimal Amount, int Orders, decimal SharePercent, bool Selected);

public sealed record SalesAppRowData(int AppId, string Name, string Tone, int Orders, decimal Amount, decimal? Rate, decimal Commission, decimal Net,
    bool Selected);

/// <summary>A cashier row: on the daily page one row per shift; in the summary one row per cashier.</summary>
public sealed record SalesCashierRowData(string CashierId, string Name, string BranchName, SalesShift? Shift, int Orders, decimal Sales,
    decimal AverageOrder, decimal Cash, int VoidCount, decimal VoidAmount, decimal VoidRatePercent);

/// <summary>2026-10-24: one of the day's three shifts on the daily page (Entry null = not logged).</summary>
public sealed record SalesShiftCard(SalesShift Shift, int? ShiftEntryId, string? CashierName, SalesShiftStatus? Status, decimal Gross, int Orders,
    DateTime? ClosedAt, string? ReturnNote);

public sealed record SalesTab(string? Key, string Label, string? Tone, decimal Amount, int Orders);

public sealed record SalesChip(int? AppId, string Label, string? Tone);

public sealed class SalesDailyData
{
    public SalesBranchOption Branch { get; init; } = null!;
    public DateOnly Day { get; init; }
    public DailySalesEntry? Entry { get; init; }
    public string? ApprovedByName { get; init; }
    public string? UnlockedByName { get; init; }
    public List<SalesShiftCard> ShiftCards { get; init; } = new();
    /// <summary>SalesRules.CanApproveDay of the day's shifts (≥ 1 shift, all closed).</summary>
    public bool CanBeApproved { get; init; }
    public SalesKpis Current { get; init; } = new();
    public SalesKpis Previous { get; init; } = new();
    public List<SalesTab> ChannelTabs { get; init; } = new();
    public List<SalesChip> AppChips { get; init; } = new();
    public List<SalesShareRow> Channels { get; init; } = new();
    public List<SalesShareRow> Payments { get; init; } = new();
    public List<SalesAppRowData> Apps { get; init; } = new();
    public SalesAppRowData? AppsTotal { get; init; }
    public List<SalesCashierRowData> Cashiers { get; init; } = new();
    public SalesCashierRowData? CashiersTotal { get; init; }
    public List<(string Id, string Name)> CashierOptions { get; init; } = new();
    public List<(int Id, string FileName, bool IsImage, SalesShift Shift)> Attachments { get; init; } = new();
    public List<(SalesShift Shift, string Notes)> ShiftNotes { get; init; } = new();
}

public sealed record SalesDayPoint(DateOnly Day, decimal Value);

public sealed record SalesStackDay(DateOnly Day, decimal Total, List<(string Key, string Label, string Tone, decimal Amount)> Parts);

public sealed record SalesBranchBar(int BranchId, string Name, decimal Total, List<(string Key, string Label, string Tone, decimal Amount)> Parts);

public sealed record SalesWeekdayRow(DayOfWeek Day, string Label, decimal Average, bool IsTop);

public sealed record SalesHeatCell(DayOfWeek Day, SalesShift Shift, decimal Average, int Level = 0);

public sealed class SalesSummaryData
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public DateOnly PrevFrom { get; init; }
    public DateOnly PrevTo { get; init; }
    public List<SalesBranchOption> Branches { get; init; } = new();
    public SalesKpis Current { get; init; } = new();
    public SalesKpis Previous { get; init; } = new();
    public List<SalesDayPoint> GrossSeries { get; init; } = new();
    public List<SalesDayPoint> OrdersSeries { get; init; } = new();
    public List<SalesDayPoint> PreviousGrossSeries { get; init; } = new();
    public List<SalesTab> ChannelTabs { get; init; } = new();
    public List<SalesChip> AppChips { get; init; } = new();
    public List<SalesStackDay> DailyByChannel { get; init; } = new();
    public List<(string Key, string Label, string Tone)> StackLegend { get; init; } = new();
    public List<SalesAppRowData> Apps { get; init; } = new();
    public SalesAppRowData? AppsTotal { get; init; }
    public List<SalesBranchBar> BranchBars { get; init; } = new();
    public List<SalesShareRow> Payments { get; init; } = new();
    public decimal PaymentsTotal { get; init; }
    public List<SalesWeekdayRow> Weekdays { get; init; } = new();
    public List<SalesHeatCell> Heat { get; init; } = new();
    public decimal HeatMax { get; init; }
    public List<SalesCashierRowData> TopCashiers { get; init; } = new();
    public List<(string Id, string Name)> CashierOptions { get; init; } = new();
    public int ApprovedDays { get; init; }
}

// ======================================================================== service

public class SalesMetricsService : ISalesMetricsService
{
    private readonly IApplicationDbContext _context;
    private readonly IBranchAccessService _branchAccess;
    private readonly ISalesLookupService _lookup;
    private readonly UserManager<ApplicationUser> _users;

    public SalesMetricsService(IApplicationDbContext context, IBranchAccessService branchAccess, ISalesLookupService lookup,
        UserManager<ApplicationUser> users)
    {
        _context = context;
        _branchAccess = branchAccess;
        _lookup = lookup;
        _users = users;
    }

    public async Task<List<SalesBranchOption>> BranchesAsync(CancellationToken ct = default)
    {
        var scope = await _branchAccess.GetAccessibleBranchIdsAsync();
        var rows = await _context.Branches.AsNoTracking()
            .Where(b => b.IsActive && (scope == null || scope.Contains(b.Id)))
            .Select(b => new { b.Id, b.Name, b.NameEn, b.Code })
            .ToListAsync(ct);
        return rows.Select(b => new SalesBranchOption(b.Id, UiLanguage.Pick(b.Name, b.NameEn), b.Code))
            .OrderBy(b => b.Name).ToList();
    }

    public async Task<Dictionary<string, string>> UserNamesAsync(IEnumerable<string> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Where(i => !string.IsNullOrEmpty(i)).Distinct().ToList();
        if (ids.Count == 0)
            return new Dictionary<string, string>();
        return await _users.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    // ------------------------------------------------------------------ raw rows (shift grain)

    private sealed record ShiftRow(int Id, int DayId, int BranchId, DateOnly Day, SalesShift Shift, string CashierId, SalesShiftStatus Status,
        decimal Gross, int Orders, int VoidCount, decimal VoidAmount);
    private sealed record ChannelRow(int ShiftId, SalesChannel Channel, decimal Amount, int Orders);
    private sealed record AppRow(int ShiftId, int AppId, decimal Amount, int Orders, decimal Rate, decimal Commission);
    private sealed record PayRow(int ShiftId, SalesPaymentMethod Method, decimal Amount, int Orders);

    private sealed class Dataset
    {
        public List<ShiftRow> Shifts { get; init; } = new();
        public List<ChannelRow> Channels { get; init; } = new();
        public List<AppRow> Apps { get; init; } = new();
        public List<PayRow> Payments { get; init; } = new();

        public Dataset Where(Func<ShiftRow, bool> predicate)
        {
            var shifts = Shifts.Where(predicate).ToList();
            var ids = shifts.Select(s => s.Id).ToHashSet();
            return new Dataset
            {
                Shifts = shifts,
                Channels = Channels.Where(r => ids.Contains(r.ShiftId)).ToList(),
                Apps = Apps.Where(r => ids.Contains(r.ShiftId)).ToList(),
                Payments = Payments.Where(r => ids.Contains(r.ShiftId)).ToList()
            };
        }

        /// <summary>The shift + cashier filters (they narrow everything now that every number is per shift).</summary>
        public Dataset Filter(SalesFilter f) =>
            f.ShiftValue is null && f.Cashier is null ? this
            : Where(s => (f.ShiftValue is null || s.Shift == f.ShiftValue) && (f.Cashier is null || s.CashierId == f.Cashier));
    }

    /// <summary>Loads the shifts (+ lines) of the branches in [from, to], always intersected with the caller's scope.</summary>
    private async Task<Dataset> LoadAsync(IReadOnlyCollection<int>? branchIds, DateOnly from, DateOnly to, bool approvedDaysOnly, CancellationToken ct)
    {
        var scope = await _branchAccess.GetAccessibleBranchIdsAsync();
        var q = _context.SalesShiftEntries.AsNoTracking()
            .Where(s => s.Day.BusinessDate >= from && s.Day.BusinessDate <= to)
            .Where(s => scope == null || scope.Contains(s.Day.BranchId));
        if (branchIds is { Count: > 0 })
            q = q.Where(s => branchIds.Contains(s.Day.BranchId));
        if (approvedDaysOnly)
            q = q.Where(s => s.Day.Status == SalesEntryStatus.Approved);

        var shifts = await q.Select(s => new ShiftRow(s.Id, s.DailySalesEntryId, s.Day.BranchId, s.Day.BusinessDate, s.Shift, s.CashierUserId,
            s.Status, s.Gross, s.Orders, s.VoidCount, s.VoidAmount)).ToListAsync(ct);
        var ids = q.Select(s => s.Id);
        return new Dataset
        {
            Shifts = shifts,
            Channels = await _context.DailySalesChannelLines.AsNoTracking().Where(l => ids.Contains(l.SalesShiftEntryId))
                .Select(l => new ChannelRow(l.SalesShiftEntryId, l.Channel, l.Amount, l.Orders)).ToListAsync(ct),
            Apps = await _context.DailySalesAppLines.AsNoTracking().Where(l => ids.Contains(l.SalesShiftEntryId))
                .Select(l => new AppRow(l.SalesShiftEntryId, l.SalesAppId, l.Amount, l.Orders, l.CommissionRate, l.CommissionAmount)).ToListAsync(ct),
            Payments = await _context.DailySalesPaymentLines.AsNoTracking().Where(l => ids.Contains(l.SalesShiftEntryId))
                .Select(l => new PayRow(l.SalesShiftEntryId, l.Method, l.Amount, l.Orders)).ToListAsync(ct)
        };
    }

    // ------------------------------------------------------------------ THE KPI rule

    /// <summary>
    /// قاعدة الفلاتر: الشيفت/الكاشير بيفلتروا كل حاجة (الداتا متسجلة لكل شيفت)؛ القناة/التطبيق → أرقام القناة أو التطبيق؛
    /// طريقة الدفع → أرقام الطريقة. قناة + طريقة دفع مع بعض = الرقم مش موجود → «—». الإلغاءات متسجلة للشيفت بس، فبتظهر
    /// «—» مع فلتر قناة أو طريقة دفع.
    /// </summary>
    private static SalesKpis Kpis(Dataset all, SalesFilter f)
    {
        var d = all.Filter(f);
        var hasData = d.Shifts.Count > 0;
        if (f.IsCrossed)
            return new SalesKpis { HasData = hasData };

        var allCommission = d.Apps.Sum(a => a.Commission);
        var allApps = d.Apps.Sum(a => a.Amount);

        if (f.ChannelValue is SalesChannel channel)
        {
            if (channel == SalesChannel.DeliveryApps)
            {
                var apps = f.App is int appId ? d.Apps.Where(a => a.AppId == appId).ToList() : d.Apps;
                var gross = apps.Sum(a => a.Amount);
                var orders = apps.Sum(a => a.Orders);
                var commission = apps.Sum(a => a.Commission);
                return new SalesKpis
                {
                    HasData = hasData, Gross = gross, Orders = orders, Commission = commission,
                    Net = SalesCommission.Net(gross, commission), AverageOrder = SalesCommission.AverageOrder(gross, orders), AppsSales = gross
                };
            }
            var lines = d.Channels.Where(c => c.Channel == channel).ToList();
            var g = lines.Sum(c => c.Amount);
            var o = lines.Sum(c => c.Orders);
            return new SalesKpis { HasData = hasData, Gross = g, Orders = o, Commission = 0m, Net = g, AverageOrder = SalesCommission.AverageOrder(g, o), AppsSales = 0m };
        }

        if (f.PayValue is SalesPaymentMethod method)
        {
            var lines = d.Payments.Where(p => p.Method == method).ToList();
            var g = lines.Sum(p => p.Amount);
            var o = lines.Sum(p => p.Orders);
            var commission = method == SalesPaymentMethod.ViaApp ? allCommission : 0m;
            return new SalesKpis
            {
                HasData = hasData, Gross = g, Orders = o, Commission = commission, Net = SalesCommission.Net(g, commission),
                AverageOrder = SalesCommission.AverageOrder(g, o), AppsSales = method == SalesPaymentMethod.ViaApp ? allApps : 0m
            };
        }

        var gross0 = d.Shifts.Sum(s => s.Gross);
        var orders0 = d.Shifts.Sum(s => s.Orders);
        return new SalesKpis
        {
            HasData = hasData, Gross = gross0, Orders = orders0, Commission = allCommission, Net = SalesCommission.Net(gross0, allCommission),
            AverageOrder = SalesCommission.AverageOrder(gross0, orders0), VoidCount = d.Shifts.Sum(s => s.VoidCount),
            VoidAmount = d.Shifts.Sum(s => s.VoidAmount), AppsSales = allApps
        };
    }

    private static decimal Share(decimal part, decimal whole) => whole == 0 ? 0m : Math.Round(part / whole * 100m, 1);

    private static decimal VoidRate(int voids, int orders) => orders == 0 ? 0m : Math.Round((decimal)voids / orders * 100m, 1);

    private static List<SalesTab> Tabs(Dataset d)
    {
        var tabs = new List<SalesTab> { new(null, UiText.T("الكل"), null, d.Shifts.Sum(s => s.Gross), d.Shifts.Sum(s => s.Orders)) };
        foreach (var c in SalesText.Channels)
        {
            var lines = d.Channels.Where(l => l.Channel == c).ToList();
            tabs.Add(new SalesTab(SalesText.ChannelKey(c), SalesText.Channel(c), SalesText.ChannelTone(c), lines.Sum(l => l.Amount), lines.Sum(l => l.Orders)));
        }
        return tabs;
    }

    private static List<SalesShareRow> ChannelRows(Dataset d, SalesFilter f)
    {
        var total = d.Channels.Sum(c => c.Amount);
        return SalesText.Channels.Select(c =>
        {
            var lines = d.Channels.Where(l => l.Channel == c).ToList();
            var amount = lines.Sum(l => l.Amount);
            return new SalesShareRow(SalesText.ChannelKey(c), SalesText.Channel(c), SalesText.ChannelTone(c), amount, lines.Sum(l => l.Orders),
                Share(amount, total), f.ChannelValue == c);
        }).ToList();
    }

    private static List<SalesShareRow> PaymentRows(Dataset d, SalesFilter f, HashSet<SalesPaymentMethod> active)
    {
        var total = d.Payments.Sum(p => p.Amount);
        return SalesText.PaymentMethods
            .Where(m => active.Contains(m) || d.Payments.Any(p => p.Method == m))
            .Select(m =>
            {
                var lines = d.Payments.Where(p => p.Method == m).ToList();
                var amount = lines.Sum(l => l.Amount);
                return new SalesShareRow(SalesText.PaymentKey(m), SalesText.PaymentShort(m), SalesText.PaymentTone(m), amount, lines.Sum(l => l.Orders),
                    Share(amount, total), f.PayValue == m);
            }).ToList();
    }

    private static (List<SalesAppRowData> Rows, SalesAppRowData? Total) AppRows(Dataset d, SalesFilter f, List<SalesApp> apps)
    {
        var rows = apps
            .Where(a => a.IsActive || d.Apps.Any(l => l.AppId == a.Id))
            .Select(a =>
            {
                var lines = d.Apps.Where(l => l.AppId == a.Id).ToList();
                var amount = lines.Sum(l => l.Amount);
                var commission = lines.Sum(l => l.Commission);
                // the rate shown = the snapshot when the period has a single rate, else the effective average
                var rates = lines.Select(l => l.Rate).Distinct().ToList();
                decimal? rate = rates.Count == 1 ? rates[0] : amount == 0 ? null : Math.Round(commission / amount * 100m, 1);
                return new SalesAppRowData(a.Id, SalesText.AppName(a), SalesText.AppTone(a.Color), lines.Sum(l => l.Orders), amount, rate,
                    commission, SalesCommission.Net(amount, commission), f.App == a.Id);
            }).ToList();
        if (rows.Count == 0)
            return (rows, null);
        var totalAmount = rows.Sum(r => r.Amount);
        var totalCommission = rows.Sum(r => r.Commission);
        var total = new SalesAppRowData(0, UiText.T("الإجمالي"), string.Empty, rows.Sum(r => r.Orders), totalAmount,
            totalAmount == 0 ? null : Math.Round(totalCommission / totalAmount * 100m, 1), totalCommission,
            SalesCommission.Net(totalAmount, totalCommission), false);
        return (rows, total);
    }

    private static SalesCashierRowData CashierTotal(IEnumerable<SalesCashierRowData> rows)
    {
        var list = rows.ToList();
        var sales = list.Sum(r => r.Sales);
        var orders = list.Sum(r => r.Orders);
        var voids = list.Sum(r => r.VoidCount);
        return new SalesCashierRowData(string.Empty, UiText.T("الإجمالي"), string.Empty, null, orders, sales, SalesCommission.AverageOrder(sales, orders),
            list.Sum(r => r.Cash), voids, list.Sum(r => r.VoidAmount), VoidRate(voids, orders));
    }

    /// <summary>One cashier row from a set of shift rows: sales/orders from the shifts, cash = their «نقدي» payment lines.</summary>
    private static SalesCashierRowData CashierRow(string id, string name, string branch, SalesShift? shift, IReadOnlyCollection<ShiftRow> shifts, Dataset d)
    {
        var ids = shifts.Select(s => s.Id).ToHashSet();
        var sales = shifts.Sum(s => s.Gross);
        var orders = shifts.Sum(s => s.Orders);
        var voids = shifts.Sum(s => s.VoidCount);
        var cash = d.Payments.Where(p => ids.Contains(p.ShiftId) && p.Method == SalesPaymentMethod.Cash).Sum(p => p.Amount);
        return new SalesCashierRowData(id, name, branch, shift, orders, sales, SalesCommission.AverageOrder(sales, orders), cash, voids,
            shifts.Sum(s => s.VoidAmount), VoidRate(voids, orders));
    }

    private static List<SalesChip> Chips(List<SalesApp> apps, Dataset d)
    {
        var chips = new List<SalesChip> { new(null, UiText.T("كل التطبيقات"), null) };
        chips.AddRange(apps.Where(a => a.IsActive || d.Apps.Any(l => l.AppId == a.Id))
            .Select(a => new SalesChip(a.Id, SalesText.AppName(a), SalesText.AppTone(a.Color))));
        return chips;
    }

    // ------------------------------------------------------------------ daily

    public async Task<SalesDailyData> DailyAsync(int branchId, SalesFilter filter, CancellationToken ct = default)
    {
        if (!await _branchAccess.CanAccessBranchAsync(branchId))
            throw new UnauthorizedAccessException();

        var day = filter.Day;
        var branch = (await BranchesAsync(ct)).FirstOrDefault(b => b.Id == branchId)
                     ?? await _context.Branches.AsNoTracking().Where(b => b.Id == branchId)
                         .Select(b => new SalesBranchOption(b.Id, b.Name, b.Code)).FirstAsync(ct);
        var data = await LoadAsync(new[] { branchId }, day.AddDays(-1), day, approvedDaysOnly: false, ct);
        var today = data.Where(s => s.Day == day);
        var yesterday = data.Where(s => s.Day == day.AddDays(-1));
        var filtered = today.Filter(filter);

        var entry = await _context.DailySalesEntries.AsNoTracking()
            .Include(e => e.Shifts).ThenInclude(s => s.Attachments)
            .FirstOrDefaultAsync(e => e.BranchId == branchId && e.BusinessDate == day, ct);
        var apps = await _lookup.AppsAsync(includeInactive: true, ct);
        var active = await _lookup.ActivePaymentMethodsAsync(ct);
        var (appRows, appsTotal) = AppRows(filtered, filter, apps);

        // every cashier who ever logged a shift at this branch (the «الكاشير» filter)
        var cashierIds = await _context.SalesShiftEntries.AsNoTracking().Where(s => s.Day.BranchId == branchId)
            .Select(s => s.CashierUserId).Distinct().ToListAsync(ct);
        var names = await UserNamesAsync(cashierIds.Concat(entry?.Shifts.Select(s => s.CashierUserId) ?? Enumerable.Empty<string>())
            .Append(entry?.ApprovedBy ?? "").Append(entry?.UnlockedBy ?? ""), ct);
        string Name(string id) => names.GetValueOrDefault(id, "—");

        var cashiers = filtered.Shifts.OrderBy(s => s.Shift)
            .Select(s => CashierRow(s.CashierId, Name(s.CashierId), branch.Name, s.Shift, new[] { s }, filtered)).ToList();

        var shiftEntries = entry?.Shifts.ToList() ?? new List<SalesShiftEntry>();
        return new SalesDailyData
        {
            Branch = branch,
            Day = day,
            Entry = entry,
            ApprovedByName = entry?.ApprovedBy is { } ab ? Name(ab) : null,
            UnlockedByName = entry?.UnlockedBy is { } ub ? Name(ub) : null,
            ShiftCards = SalesText.Shifts.Select(sh =>
            {
                var s = shiftEntries.FirstOrDefault(x => x.Shift == sh);
                return s is null
                    ? new SalesShiftCard(sh, null, null, null, 0m, 0, null, null)
                    : new SalesShiftCard(sh, s.Id, Name(s.CashierUserId), s.Status, s.Gross, s.Orders, s.ClosedAt,
                        s.Status == SalesShiftStatus.Open ? s.ReturnNote : null);
            }).ToList(),
            CanBeApproved = SalesRules.CanApproveDay(shiftEntries.Select(s => s.Status).ToList()),
            Current = Kpis(today, filter),
            Previous = Kpis(yesterday, filter),
            ChannelTabs = Tabs(filtered),
            AppChips = Chips(apps, filtered),
            Channels = ChannelRows(filtered, filter),
            Payments = PaymentRows(filtered, filter, active),
            Apps = appRows,
            AppsTotal = appsTotal,
            Cashiers = cashiers,
            CashiersTotal = cashiers.Count > 0 ? CashierTotal(cashiers) : null,
            CashierOptions = cashierIds.Select(id => (id, Name(id))).OrderBy(c => c.Item2).ToList(),
            Attachments = shiftEntries.OrderBy(s => s.Shift).SelectMany(s => s.Attachments.Where(a => a.IsActive).OrderBy(a => a.Id)
                .Select(a => (a.Id, a.FileName, a.IsImage, s.Shift))).ToList(),
            ShiftNotes = shiftEntries.Where(s => !string.IsNullOrWhiteSpace(s.Notes)).OrderBy(s => s.Shift).Select(s => (s.Shift, s.Notes!)).ToList()
        };
    }

    // ------------------------------------------------------------------ summary

    public async Task<SalesSummaryData> SummaryAsync(IReadOnlyCollection<int> branchIds, SalesFilter filter, CancellationToken ct = default)
    {
        var (from, to, prevFrom, prevTo) = filter.Period();
        var branches = await BranchesAsync(ct);
        var selected = branchIds.Count > 0 ? branches.Where(b => branchIds.Contains(b.Id)).ToList() : branches;
        var ids = selected.Select(b => b.Id).ToList();
        if (ids.Count == 0)
            return new SalesSummaryData { From = from, To = to, PrevFrom = prevFrom, PrevTo = prevTo, Branches = selected };

        var data = await LoadAsync(ids, prevFrom < from ? prevFrom : from, to, approvedDaysOnly: true, ct);
        var cur = data.Where(s => s.Day >= from && s.Day <= to);
        var prev = data.Where(s => s.Day >= prevFrom && s.Day <= prevTo);
        var curF = cur.Filter(filter);
        var apps = await _lookup.AppsAsync(includeInactive: true, ct);
        var active = await _lookup.ActivePaymentMethodsAsync(ct);
        var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(i => from.AddDays(i)).ToList();
        var prevDays = Enumerable.Range(0, prevTo.DayNumber - prevFrom.DayNumber + 1).Select(i => prevFrom.AddDays(i)).ToList();

        // KPI per day (sparklines + trend), under the same filter rule
        var perDay = days.Select(d => (Day: d, K: Kpis(cur.Where(s => s.Day == d), filter))).ToList();
        var prevPerDay = prevDays.Select(d => (Day: d, K: Kpis(prev.Where(s => s.Day == d), filter))).ToList();

        // stacked daily by channel: one channel / one app when that filter is set, else the four channels
        var legend = new List<(string Key, string Label, string Tone)>();
        Func<Dataset, List<(string Key, string Label, string Tone, decimal Amount)>> parts;
        if (filter.App is int appId && apps.FirstOrDefault(a => a.Id == appId) is { } app)
        {
            legend.Add(("app" + appId, SalesText.AppName(app), SalesText.AppTone(app.Color)));
            parts = d => new() { (legend[0].Key, legend[0].Label, legend[0].Tone, d.Apps.Where(a => a.AppId == appId).Sum(a => a.Amount)) };
        }
        else
        {
            var channels = filter.ChannelValue is SalesChannel only ? new[] { only } : SalesText.Channels;
            legend.AddRange(channels.Select(c => (SalesText.ChannelKey(c), SalesText.Channel(c), SalesText.ChannelTone(c))));
            parts = d => channels.Select(c => (SalesText.ChannelKey(c), SalesText.Channel(c), SalesText.ChannelTone(c),
                d.Channels.Where(l => l.Channel == c).Sum(l => l.Amount))).ToList();
        }
        var stack = days.Select(d =>
        {
            var p = parts(curF.Where(s => s.Day == d));
            return new SalesStackDay(d, p.Sum(x => x.Amount), p);
        }).ToList();

        // branch composition (channels per branch)
        var branchBars = selected.Select(b =>
        {
            var bd = curF.Where(s => s.BranchId == b.Id);
            var p = SalesText.Channels.Select(c => (SalesText.ChannelKey(c), SalesText.Channel(c), SalesText.ChannelTone(c),
                bd.Channels.Where(l => l.Channel == c).Sum(l => l.Amount))).ToList();
            return new SalesBranchBar(b.Id, b.Code is null ? b.Name : $"{b.Code} · {b.Name}", bd.Shifts.Sum(s => s.Gross), p);
        }).OrderByDescending(b => b.Total).ToList();

        // weekday averages (per date: the selected branches' filtered gross; averaged over the dates with data)
        var datedGross = perDay.Where(x => curF.Shifts.Any(s => s.Day == x.Day) && x.K.Gross is not null)
            .Select(x => (x.Day, Gross: x.K.Gross!.Value)).ToList();
        var weekdayOrder = Enumerable.Range(0, 7).Select(i => (DayOfWeek)(((int)BranchAudit.Domain.Common.AppClock.FirstDayOfWeek + i) % 7)).ToList();
        var weekdayAvg = weekdayOrder.Select(w =>
        {
            var values = datedGross.Where(x => x.Day.DayOfWeek == w).Select(x => x.Gross).ToList();
            return (Day: w, Avg: values.Count == 0 ? 0m : Math.Round(values.Average(), 0));
        }).ToList();
        var topAvg = weekdayAvg.Max(x => x.Avg);
        var weekdays = weekdayAvg.Select(x => new SalesWeekdayRow(x.Day, SalesText.Weekday(x.Day), x.Avg, topAvg > 0 && x.Avg == topAvg)).ToList();

        // heatmap weekday × shift: per date + shift the KPI gross (all selected branches), averaged per weekday
        var heatValues = cur.Shifts.Select(s => (s.Day, s.Shift)).Distinct()
            .Select(k => (k.Day, k.Shift, Gross: Kpis(cur.Where(s => s.Day == k.Day && s.Shift == k.Shift), filter).Gross ?? 0m)).ToList();
        var heat = weekdayOrder.SelectMany(w => SalesText.Shifts.Select(sh =>
        {
            var values = heatValues.Where(h => h.Day.DayOfWeek == w && h.Shift == sh).Select(h => h.Gross).ToList();
            return new SalesHeatCell(w, sh, values.Count == 0 ? 0m : Math.Round(values.Average(), 0));
        })).ToList();
        var heatMax = heat.Count == 0 ? 0m : heat.Max(h => h.Average);
        heat = heat.Select(h => h with { Level = heatMax == 0 || h.Average == 0 ? 0 : (int)Math.Ceiling(h.Average / heatMax * 5m) }).ToList();

        // top 5 cashiers (their shifts in the period; branch = where they logged the most)
        var names = await UserNamesAsync(cur.Shifts.Select(s => s.CashierId), ct);
        var branchName = selected.ToDictionary(b => b.Id, b => b.Name);
        var top = curF.Shifts.GroupBy(s => s.CashierId)
            .Select(g => CashierRow(g.Key, names.GetValueOrDefault(g.Key, "—"),
                branchName.GetValueOrDefault(g.GroupBy(s => s.BranchId).OrderByDescending(x => x.Count()).First().Key, ""), null, g.ToList(), curF))
            .OrderByDescending(r => r.Sales).Take(5).ToList();

        var (appRows, appsTotal) = AppRows(curF, filter, apps);
        var payments = PaymentRows(curF, filter, active);

        return new SalesSummaryData
        {
            From = from, To = to, PrevFrom = prevFrom, PrevTo = prevTo,
            Branches = selected,
            Current = Kpis(cur, filter),
            Previous = Kpis(prev, filter),
            GrossSeries = perDay.Select(x => new SalesDayPoint(x.Day, x.K.Gross ?? 0m)).ToList(),
            OrdersSeries = perDay.Select(x => new SalesDayPoint(x.Day, x.K.Orders ?? 0)).ToList(),
            PreviousGrossSeries = prevPerDay.Select(x => new SalesDayPoint(x.Day, x.K.Gross ?? 0m)).ToList(),
            ChannelTabs = Tabs(curF),
            AppChips = Chips(apps, curF),
            DailyByChannel = stack,
            StackLegend = legend,
            Apps = appRows,
            AppsTotal = appsTotal,
            BranchBars = branchBars,
            Payments = payments,
            PaymentsTotal = payments.Sum(p => p.Amount),
            Weekdays = weekdays,
            Heat = heat,
            HeatMax = heatMax,
            TopCashiers = top,
            CashierOptions = names.OrderBy(n => n.Value).Select(n => (n.Key, n.Value)).ToList(),
            ApprovedDays = cur.Shifts.Select(s => (s.BranchId, s.Day)).Select(x => x.Day).Distinct().Count()
        };
    }
}
