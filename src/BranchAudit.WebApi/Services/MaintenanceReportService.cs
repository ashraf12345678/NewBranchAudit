using System.Globalization;
using System.Text;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-06 (maintenance phase 5): the period a maintenance report covers. Built only from the app's existing
/// calendar (AppClock.Today, AppClock.FirstDayOfWeek — not changed here). From/To are business-local dates, To
/// inclusive; the current week/month runs to today.
/// </summary>
public sealed class MaintenanceReportPeriod
{
    public string Kind { get; init; } = "month"; // week | month | custom
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public DateTime FromUtc => AppClock.StartOfDayUtc(From);
    public DateTime ToUtc => AppClock.StartOfDayUtc(To.AddDays(1));
    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>The previous period of the same length, right before this one.</summary>
    public (DateTime FromUtc, DateTime ToUtc) Previous => (AppClock.StartOfDayUtc(From.AddDays(-Days)), FromUtc);

    public const int MaxCustomDays = 366;

    /// <summary>The app's week start for any date (same formula as AppClock.WeekStart, which only covers today).</summary>
    public static DateOnly WeekStartOf(DateOnly d) =>
        d.AddDays(-(((int)d.DayOfWeek - (int)AppClock.FirstDayOfWeek + 7) % 7));

    public static MaintenanceReportPeriod Resolve(string? period, DateOnly? from, DateOnly? to)
    {
        var today = AppClock.Today;
        switch (period)
        {
            case "week":
            {
                var start = WeekStartOf(from ?? today);
                var end = start.AddDays(6);
                return new MaintenanceReportPeriod { Kind = "week", From = start, To = end > today ? today : end };
            }
            case "custom" when from.HasValue && to.HasValue:
            {
                var (a, b) = from.Value <= to.Value ? (from.Value, to.Value) : (to.Value, from.Value);
                if (b.DayNumber - a.DayNumber + 1 > MaxCustomDays)
                    a = b.AddDays(-(MaxCustomDays - 1));
                return new MaintenanceReportPeriod { Kind = "custom", From = a, To = b };
            }
            default:
            {
                var anchor = from ?? today;
                var start = new DateOnly(anchor.Year, anchor.Month, 1);
                var end = start.AddMonths(1).AddDays(-1);
                return new MaintenanceReportPeriod { Kind = "month", From = start, To = end > today ? today : end };
            }
        }
    }

    // ---- Notification code: kind × 100000000 + yyyyMMdd (NotificationEntityType.MaintenanceReport) ----
    public static int Code(bool isWeek, DateOnly start) => (isWeek ? 1 : 2) * 100_000_000 + start.Year * 10000 + start.Month * 100 + start.Day;

    public static (string Kind, DateOnly Start)? Decode(int code)
    {
        var kind = code / 100_000_000;
        var ymd = code % 100_000_000;
        if (kind is not (1 or 2))
            return null;
        try { return (kind == 1 ? "week" : "month", new DateOnly(ymd / 10000, ymd / 100 % 100, ymd % 100)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}

/// <summary>
/// 2026-10-06 (maintenance phase 5): builds «تقرير الصيانة والمصروفات» and its CSV. Every number comes from
/// IMaintenanceMetricsService (same as the home and the branches &amp; assets page). Recommendation rules are fixed
/// and documented in MemoryClaude/maintenance-module-plan.md → "Phase 5 built".
/// </summary>
public interface IMaintenanceReportService
{
    Task<MaintenanceReportViewModel> BuildAsync(MaintenanceReportPeriod period, int? branchId);
    byte[] BuildCsv(MaintenanceReportViewModel vm);
}

public class MaintenanceReportService : IMaintenanceReportService
{
    /// <summary>Recommendation thresholds (see the plan file).</summary>
    public const int SupplierSlaReviewPercent = 70;
    public const int SupplierSlaMinWorkOrders = 3;
    public const decimal CategoryGrowthFactor = 1.5m;
    public const int TopWorkOrders = 3;
    public const int ChartMonths = 6;

    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceMetricsService _metrics;
    private readonly IMaintenanceSettingsService _settings;

    public MaintenanceReportService(IApplicationDbContext context, IWorkOrderService workOrders,
        IMaintenanceMetricsService metrics, IMaintenanceSettingsService settings)
    {
        _context = context;
        _workOrders = workOrders;
        _metrics = metrics;
        _settings = settings;
    }

    public async Task<MaintenanceReportViewModel> BuildAsync(MaintenanceReportPeriod period, int? branchId)
    {
        var scope = await _workOrders.ScopedAsync();
        var settings = await _settings.GetAsync();
        var (from, to) = (period.FromUtc, period.ToUtc);
        var (pFrom, pTo) = period.Previous;

        var branches = await _context.Branches.Where(b => b.IsActive)
            .OrderBy(b => b.Name)
            .Select(b => new { b.Id, b.Name, b.NameEn })
            .ToListAsync();
        var branchNames = branches.ToDictionary(b => b.Id, b => UiLanguage.Pick(b.Name, b.NameEn));
        if (branchId.HasValue && !branchNames.ContainsKey(branchId.Value))
            branchId = null;

        var vm = new MaintenanceReportViewModel
        {
            Period = period,
            BranchId = branchId,
            BranchName = branchId.HasValue ? branchNames[branchId.Value] : null,
            Branches = branches.Select(b => new MaintenanceOption { Id = b.Id, Name = branchNames[b.Id] }).ToList(),
            Settings = settings,
            SlaTarget = settings.SlaComplianceTargetPercent
        };

        // ---- KPIs (+ previous period of the same length; a change is shown only when that period has data) ----
        vm.Spend = await _metrics.SpendAsync(scope, branchId, from, to);
        var prevSpend = await _metrics.SpendAsync(scope, branchId, pFrom, pTo);
        vm.PrevSpend = prevSpend > 0 ? prevSpend : null;

        vm.Closed = await _metrics.ClosedCountAsync(scope, branchId, from, to);
        var prevClosed = await _metrics.ClosedCountAsync(scope, branchId, pFrom, pTo);
        vm.PrevClosed = prevClosed > 0 ? prevClosed : null;

        (vm.SlaOnTime, vm.SlaTotal) = await _metrics.SlaComplianceAsync(scope, from, to, branchId);
        var (pOn, pTotal) = await _metrics.SlaComplianceAsync(scope, pFrom, pTo, branchId);
        vm.PrevSlaPercent = pTotal > 0 ? (int)Math.Round(100.0 * pOn / pTotal) : null;

        var spentCount = await _metrics.SpentWorkOrderCountAsync(scope, branchId, from, to);
        vm.AverageCost = spentCount > 0 ? Math.Round(vm.Spend / spentCount, 2) : null;
        var prevSpentCount = await _metrics.SpentWorkOrderCountAsync(scope, branchId, pFrom, pTo);
        vm.PrevAverageCost = prevSpentCount > 0 ? Math.Round(prevSpend / prevSpentCount, 2) : null;

        var assets = await _metrics.AssetMetricsAsync(scope, branchId);
        vm.Recurring = assets.Where(a => a.IsRecurring).OrderByDescending(a => a.WorkOrdersLast90Days).ToList();

        // ---- Sections ----
        vm.Monthly = await _metrics.MonthlySpendAsync(scope, branchId, period.To, ChartMonths);

        var byBranch = await _metrics.SpendByBranchAsync(scope, from, to);
        // 2026-10-06 (fixed layout): every active branch (0 when no spend), plus any other branch with spend.
        vm.ByBranch = branchNames.Keys.Union(byBranch.Keys)
            .Where(id => !branchId.HasValue || id == branchId.Value)
            .Select(id => new HomeBranchSpend { BranchId = id, BranchName = branchNames.GetValueOrDefault(id, "—"), Amount = byBranch.GetValueOrDefault(id) })
            .OrderByDescending(b => b.Amount)
            .ThenBy(b => b.BranchName)
            .ToList();
        if (vm.ByBranch.Count > 0 && vm.Spend > 0)
        {
            var top = vm.ByBranch[0];
            vm.TopBranch = top;
            vm.TopBranchShare = (int)Math.Round(top.Amount / vm.Spend * 100);
            vm.TopBranchWorkOrder = (await _metrics.TopWorkOrdersAsync(scope, top.BranchId, from, to, 1)).FirstOrDefault();
        }

        vm.ByCategory = await _metrics.SpendByCategoryAsync(scope, branchId, from, to);
        vm.Top = await _metrics.TopWorkOrdersAsync(scope, branchId, from, to, TopWorkOrders);
        vm.Suppliers = await _metrics.SupplierPerformanceAsync(scope, branchId, from, to);

        // ---- Recommendations (fixed rules, real data only; nothing when no rule fires) ----
        foreach (var a in assets.Where(a => !a.IsRetired && (a.RepairCostOverLimit || a.IsRecurring)))
        {
            var where = branchNames.GetValueOrDefault(a.BranchId, "—");
            vm.Recommendations.Add(a.RepairCostOverLimit
                ? UiText.T("استبدال {0} ({1}): تكلفة إصلاحه في 12 شهر {2} = {3}% من سعر الاستبدال {4}.", a.Name, where,
                    MaintenanceText.Money(a.RepairCostLast12Months, settings),
                    (int)Math.Round(a.RepairCostLast12Months / a.ReplacementCost!.Value * 100), MaintenanceText.Money(a.ReplacementCost.Value, settings))
                : UiText.T("استبدال {0} ({1})؟ {2} أعطال في آخر 90 يوم.", a.Name, where, a.WorkOrdersLast90Days));
        }
        foreach (var s in vm.Suppliers.Where(s => s.CompletedWorkOrders >= SupplierSlaMinWorkOrders && s.SlaPercent < SupplierSlaReviewPercent))
            vm.Recommendations.Add(UiText.T("مراجعة المورد {0}: {1}% بس من أوامره خلصت في الـSLA ({2} من {3}).", s.Name, s.SlaPercent!.Value, s.OnTime, s.CompletedWorkOrders));

        var prevCategories = (await _metrics.SpendByCategoryAsync(scope, branchId, pFrom, pTo)).ToDictionary(c => c.CategoryId ?? 0, c => c.Amount);
        foreach (var c in vm.ByCategory)
        {
            if (prevCategories.TryGetValue(c.CategoryId ?? 0, out var prev) && prev > 0 && c.Amount >= prev * CategoryGrowthFactor)
                vm.Recommendations.Add(UiText.T("مصروف «{0}» زاد {1}% عن الفترة السابقة ({2} ← {3}).", c.Name,
                    (int)Math.Round((c.Amount - prev) / prev * 100), MaintenanceText.Money(prev, settings), MaintenanceText.Money(c.Amount, settings)));
        }

        return vm;
    }

    /// <summary>One CSV with the report's tables, UTF-8 with BOM (Excel opens the Arabic correctly), current filters.</summary>
    public byte[] BuildCsv(MaintenanceReportViewModel vm)
    {
        var s = vm.Settings;
        var inv = CultureInfo.InvariantCulture;
        string Num(decimal? d) => d?.ToString("0.##", inv) ?? string.Empty;
        var sb = new StringBuilder();
        void Row(params string?[] cells) =>
            sb.Append(string.Join(",", cells.Select(c => "\"" + (c ?? string.Empty).Replace("\"", "\"\"") + "\""))).Append("\r\n");

        Row(UiText.T("تقرير الصيانة والمصروفات"), vm.Title, vm.BranchName ?? UiText.T("كل الفروع"), MaintenanceText.Currency(s));
        Row();
        Row(UiText.T("المؤشر"), UiText.T("القيمة"), UiText.T("الفترة السابقة"));
        Row(UiText.T("إجمالي المصروف"), Num(vm.Spend), Num(vm.PrevSpend));
        Row(UiText.T("أوامر مغلقة"), vm.Closed.ToString(inv), vm.PrevClosed?.ToString(inv));
        Row(UiText.T("الالتزام بالـSLA %"), vm.SlaPercent?.ToString(inv), vm.PrevSlaPercent?.ToString(inv));
        Row(UiText.T("متوسط تكلفة الأمر"), Num(vm.AverageCost), Num(vm.PrevAverageCost));
        Row(UiText.T("أعطال متكررة"), vm.Recurring.Count.ToString(inv), null);
        Row();
        Row(UiText.T("المصروف الشهري"));
        foreach (var m in vm.Monthly)
            Row(new DateOnly(m.Year, m.Month, 1).ToString("yyyy-MM", inv), Num(m.Amount));
        Row();
        Row(UiText.T("حسب الفرع"));
        foreach (var b in vm.ByBranch)
            Row(b.BranchName, Num(b.Amount), vm.Spend > 0 ? Math.Round(b.Amount / vm.Spend * 100).ToString(inv) + "%" : null);
        Row();
        Row(UiText.T("حسب التصنيف"));
        foreach (var c in vm.ByCategory)
            Row(c.Name, Num(c.Amount), vm.Spend > 0 ? Math.Round(c.Amount / vm.Spend * 100).ToString(inv) + "%" : null);
        Row();
        Row(UiText.T("أعلى أوامر تكلفة"));
        Row(UiText.T("رقم التذكرة"), UiText.T("العنوان"), UiText.T("الفرع"), UiText.T("الأصل"), UiText.T("المبلغ"));
        foreach (var t in vm.Top)
            Row(t.TicketId.ToString(inv), t.Title, t.BranchName, t.AssetName, Num(t.Amount));
        Row();
        Row(UiText.T("أداء الموردين"));
        Row(UiText.T("المورد"), UiText.T("أوامر منفذة"), UiText.T("المصروف"), UiText.T("في الـSLA %"));
        foreach (var sp in vm.Suppliers)
            Row(sp.Name, sp.CompletedWorkOrders.ToString(inv), Num(sp.Spend), sp.SlaPercent?.ToString(inv));
        if (vm.Recommendations.Any())
        {
            Row();
            Row(UiText.T("توصيات"));
            foreach (var r in vm.Recommendations)
                Row(r);
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }
}

/// <summary>
/// 2026-10-06 (maintenance phase 5): «تقرير الأسبوع / الشهر جاهز». Called on every signed-in page (from
/// SidebarDataService) for the maintenance roles: makes sure the user has one notification for the week and the
/// month that just ended — created on their first visit after the new period starts, once per user per period
/// (key = NotificationEntityType.MaintenanceReport + MaintenanceReportPeriod.Code). Uses the existing bell; no new
/// table. Skipped while the module has no work order before the period's end (nothing to report yet).
/// </summary>
public interface IMaintenanceReportNotifier
{
    Task EnsureAsync(string userId);
}

public class MaintenanceReportNotifier : IMaintenanceReportNotifier
{
    private readonly IApplicationDbContext _context;
    private readonly INotificationService _notifications;

    public MaintenanceReportNotifier(IApplicationDbContext context, INotificationService notifications)
    {
        _context = context;
        _notifications = notifications;
    }

    public async Task EnsureAsync(string userId)
    {
        var today = AppClock.Today;
        var weekStart = MaintenanceReportPeriod.WeekStartOf(today).AddDays(-7);
        var monthStart = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var weekCode = MaintenanceReportPeriod.Code(true, weekStart);
        var monthCode = MaintenanceReportPeriod.Code(false, monthStart);

        var existing = await _context.Notifications
            .Where(n => n.UserId == userId && n.RelatedEntityType == Domain.Enums.NotificationEntityType.MaintenanceReport
                && (n.RelatedEntityId == weekCode || n.RelatedEntityId == monthCode))
            .Select(n => n.RelatedEntityId)
            .ToListAsync();
        if (existing.Count == 2)
            return;

        var ar = CultureInfo.GetCultureInfo("ar-EG");
        var items = new List<(string UserId, string Message, int RelatedEntityId)>();
        // Stored text → Arabic (rule 11). Only when the module had work orders by the end of that period.
        if (!existing.Contains(weekCode)
            && await _context.WorkOrders.AnyAsync(w => w.CreatedAt < AppClock.StartOfDayUtc(weekStart.AddDays(7))))
            items.Add((userId, $"تقرير الصيانة للأسبوع ({weekStart:yyyy-MM-dd} – {weekStart.AddDays(6):yyyy-MM-dd}) جاهز", weekCode));
        if (!existing.Contains(monthCode)
            && await _context.WorkOrders.AnyAsync(w => w.CreatedAt < AppClock.StartOfDayUtc(monthStart.AddMonths(1))))
            items.Add((userId, $"تقرير الصيانة لشهر {monthStart.ToString("MMMM yyyy", ar)} جاهز", monthCode));

        if (items.Count > 0)
            await _notifications.NotifyManyAsync(items, Domain.Enums.NotificationEntityType.MaintenanceReport);
    }
}
