using System.Globalization;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.Domain.Common;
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

public interface IExecutiveHomeService
{
    Task<ExecutiveHomeViewModel> BuildAsync(ClaimsPrincipal principal, ApplicationUser user, string? range, string? city, string? tab,
        CancellationToken ct = default);
}

/// <summary>
/// 2026-10-13: builds «لوحة المدير التنفيذي» (Views/Dashboard/ExecutiveHome.cshtml, docs/design/ceo-dashboard). Read-only.
/// Where every number comes from (one source each — never recompute them here):
/// - «المؤشر العام», its delta and the 12-week trend: NetworkScoreSnapshots (same formula as the QM compliance card).
/// - Branch rows (scores, previous score, open tickets, last visit, city): BranchRowsQuery; the late-visit chip =
///   BranchesOverviewViewModel.IsLate (> 30 days or never); the bands = ScoreRating.
/// - Visits done / planned: the QM KPI rule (NotCancelled, ScheduledDate in the period up to today).
/// - Open / overdue tickets: the QM KPI rules (active branches; overdue = Ticket.IsOverdue written for SQL).
/// - Resolution time + top violations: NetworkQueries (moved out of the QM service).
/// - Maintenance (spend, budget, projection, running work orders, SLA): IMaintenanceMetricsService only.
/// - «المسؤول»: the active positions that hold the matching permission and have an active holder (PositionPermission rows).
/// The city filter applies to every branch-based number; maintenance numbers stay network-wide (the budget is the company's).
/// </summary>
public class ExecutiveHomeService : IExecutiveHomeService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationService _authorization;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceMetricsService _metrics;
    private readonly IMaintenanceSettingsService _settings;
    private readonly ICompanyLogoService _company;
    private readonly CompanyOptions _companyOptions;
    private readonly IConfiguration _configuration;

    public ExecutiveHomeService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IAuthorizationService authorization,
        IWorkOrderService workOrders, IMaintenanceMetricsService metrics, IMaintenanceSettingsService settings,
        ICompanyLogoService company, IOptions<CompanyOptions> companyOptions, IConfiguration configuration)
    {
        _context = context;
        _userManager = userManager;
        _authorization = authorization;
        _workOrders = workOrders;
        _metrics = metrics;
        _settings = settings;
        _company = company;
        _companyOptions = companyOptions.Value;
        _configuration = configuration;
    }

    public static string CityName(string? city) => string.IsNullOrWhiteSpace(city) ? UiText.T("غير محدد") : city.Trim();

    public async Task<ExecutiveHomeViewModel> BuildAsync(ClaimsPrincipal principal, ApplicationUser user, string? range, string? city, string? tab,
        CancellationToken ct = default)
    {
        var today = AppClock.Today;
        range = ExecutiveRanges.Normalize(range);
        var days = ExecutiveRanges.Days(range);
        var vm = new ExecutiveHomeViewModel
        {
            FirstName = (user.FullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty,
            IsMorning = AppClock.Now.Hour < 12,
            Today = today,
            Now = AppClock.Now,
            Range = range,
            RangeDays = days,
            Tab = ExecutiveTabs.Normalize(tab),
            CompanyName = await CompanyOptions.ResolveNameAsync(_company, _companyOptions, ct),
            Target = _configuration.GetValue<decimal?>("Dashboard:ComplianceTarget") ?? 85m
        };

        // ---- branches + city filter ----
        var allRows = await BranchRowsQuery.BuildAsync(_context, _userManager, ct);
        vm.Cities = allRows.Select(r => r.AreaRegion?.Trim()).Where(c => !string.IsNullOrEmpty(c)).Select(c => c!)
            .Distinct().OrderBy(c => c).ToList();
        var selectedCity = city?.Trim();
        vm.City = !string.IsNullOrEmpty(selectedCity) && vm.Cities.Contains(selectedCity) ? selectedCity : null;
        var rows = vm.City is null ? allRows : allRows.Where(r => r.AreaRegion?.Trim() == vm.City).ToList();
        IReadOnlyCollection<int>? branchIds = vm.City is null ? null : rows.Select(r => r.BranchId).ToList();

        vm.BranchCount = rows.Count;
        vm.CityCount = rows.Select(r => CityName(r.AreaRegion)).Distinct().Count();
        foreach (var r in rows.Where(r => r.LastScore.HasValue))
        {
            var rating = ScoreRating.Of(r.LastScore!.Value, 1);
            if (rating.IsGreen) vm.CountGreen++;
            else if (rating.Tier == ScoreTier.Good) vm.CountAmber++;
            else vm.CountRed++;
        }

        // ---- period edges ----
        var periodStart = today.AddDays(-(days - 1));
        var periodStartUtc = AppClock.StartOfDayUtc(periodStart);
        var endUtc = AppClock.StartOfDayUtc(today.AddDays(1));
        var previousStartUtc = AppClock.StartOfDayUtc(periodStart.AddDays(-days));
        var nowUtc = DateTime.UtcNow.AddMinutes(1);

        await LoadScoreAsync(vm, branchIds, periodStartUtc, nowUtc, ct);
        await LoadVisitsAsync(vm, branchIds, periodStart, ct);
        await LoadTicketsAsync(vm, branchIds, ct);

        vm.AvgResolutionDays = await NetworkQueries.AverageResolutionDaysAsync(_context, periodStartUtc, endUtc, branchIds, ct);
        vm.AvgResolutionDaysPrevious = await NetworkQueries.AverageResolutionDaysAsync(_context, previousStartUtc, periodStartUtc, branchIds, ct);
        var weekStarts = Enumerable.Range(0, ExecutiveHomeViewModel.SparkWeeks)
            .Select(k => AppClock.StartOfDayUtc(today.AddDays(-7 * (ExecutiveHomeViewModel.SparkWeeks - k) + 1))).ToList();
        var perWeek = await NetworkQueries.AverageResolutionDaysPerWindowAsync(_context, weekStarts, endUtc, branchIds, ct);
        vm.ResolutionSpark = Enumerable.Range(0, ExecutiveHomeViewModel.SparkWeeks)
            .Select(k => perWeek.TryGetValue(k, out var d) ? d : (decimal?)null).ToList();

        await LoadMaintenanceAsync(vm, principal, periodStartUtc, ct);

        vm.TopViolations = await NetworkQueries.TopViolationsAsync(_context, periodStart.ToDateTime(TimeOnly.MinValue),
            today.AddDays(1).ToDateTime(TimeOnly.MinValue), 5, branchIds, ct);

        BuildRankings(vm, rows);
        BuildCities(vm, rows);
        await BuildAttentionAsync(vm, rows, branchIds, ct);
        return vm;
    }

    /// <summary>Overall score now, at the period start, and at the end of each of the last 12 weeks — one query.</summary>
    private async Task LoadScoreAsync(ExecutiveHomeViewModel vm, IReadOnlyCollection<int>? branchIds, DateTime periodStartUtc, DateTime nowUtc,
        CancellationToken ct)
    {
        // week i (0 = this week) ends at the end of (today − 7i); this week's point is "now"
        var weekEnds = Enumerable.Range(0, ExecutiveHomeViewModel.TrendWeeks)
            .Select(i => i == 0 ? nowUtc : AppClock.StartOfDayUtc(vm.Today.AddDays(1 - 7 * i)))
            .Reverse().ToList();
        var byTime = await NetworkScoreSnapshots.AtAsync(_context, weekEnds.Append(periodStartUtc).ToList(), branchIds, ct);

        if (byTime.TryGetValue(nowUtc, out var current))
        {
            vm.OverallScore = Math.Round(current.Average, 1);
            vm.BranchesInIndex = current.Branches;
        }
        if (byTime.TryGetValue(periodStartUtc, out var atStart))
            vm.OverallAtPeriodStart = Math.Round(atStart.Average, 1);
        vm.Trend = weekEnds.Select(t => byTime.TryGetValue(t, out var s) ? Math.Round(s.Average, 1) : (decimal?)null).ToList();
    }

    private async Task LoadVisitsAsync(ExecutiveHomeViewModel vm, IReadOnlyCollection<int>? branchIds, DateOnly periodStart, CancellationToken ct)
    {
        var today = vm.Today;
        var visits = _context.Visits.NotCancelled();
        if (branchIds is not null)
        {
            var ids = branchIds.ToList();
            visits = visits.Where(v => ids.Contains(v.BranchId));
        }

        // same rule as the QM «الزيارات المنجزة» KPI
        var totals = await visits
            .Where(v => v.ScheduledDate >= periodStart && v.ScheduledDate <= today)
            .GroupBy(v => 1)
            .Select(g => new { Total = g.Count(), Done = g.Count(v => v.IsCompleted) })
            .FirstOrDefaultAsync(ct);
        vm.VisitsPlanned = totals?.Total ?? 0;
        vm.VisitsCompleted = totals?.Done ?? 0;

        // sparkline: completed visits per 7-day bucket, oldest first, the last bucket ends today
        var sparkStart = today.AddDays(-(7 * ExecutiveHomeViewModel.SparkWeeks - 1));
        var perDay = await visits
            .Where(v => v.IsCompleted && v.ScheduledDate >= sparkStart && v.ScheduledDate <= today)
            .GroupBy(v => v.ScheduledDate)
            .Select(g => new { Date = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        vm.VisitsSpark = Enumerable.Range(0, ExecutiveHomeViewModel.SparkWeeks)
            .Select(k => perDay.Where(d => d.Date.DayNumber - sparkStart.DayNumber >= 7 * k && d.Date.DayNumber - sparkStart.DayNumber < 7 * (k + 1))
                .Sum(d => d.Count))
            .ToList();
    }

    private IQueryable<Ticket> ActiveBranchTickets(IReadOnlyCollection<int>? branchIds)
    {
        var tickets = _context.Tickets.Where(t => t.Branch.IsActive);
        if (branchIds is not null)
        {
            var ids = branchIds.ToList();
            tickets = tickets.Where(t => ids.Contains(t.BranchId));
        }
        return tickets;
    }

    private async Task LoadTicketsAsync(ExecutiveHomeViewModel vm, IReadOnlyCollection<int>? branchIds, CancellationToken ct)
    {
        var todayStartDt = vm.Today.ToDateTime(TimeOnly.MinValue);
        vm.OpenTickets = await ActiveBranchTickets(branchIds)
            .CountAsync(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected, ct);
        // Ticket.IsOverdue written for SQL (same as the QM KPI)
        vm.OverdueTickets = await ActiveBranchTickets(branchIds)
            .CountAsync(t => t.DueDate != null && t.DueDate < todayStartDt && t.Status != TicketStatus.Closed, ct);
    }

    private async Task LoadMaintenanceAsync(ExecutiveHomeViewModel vm, ClaimsPrincipal principal, DateTime periodStartUtc, CancellationToken ct)
    {
        vm.MaintenanceSettings = await _settings.GetAsync(ct);
        vm.CanViewMaintenance = (await _authorization.AuthorizeAsync(principal, Policies.ViewMaintenance)).Succeeded;
        if (!vm.CanViewMaintenance)
            return;

        var scope = await _workOrders.ScopedAsync();
        var end = DateTime.UtcNow.AddMinutes(1);
        vm.MonthSpend = await _metrics.SpendAsync(scope, null, MaintenanceMetricsService.MonthStartUtc, end, ct);
        vm.MonthBudget = await _metrics.MonthBudgetAsync(vm.Today.Year, vm.Today.Month, ct);
        vm.WorkOrdersRunning = await _metrics.OpenNowAsync(scope, ct);
        (vm.SlaOnTime, vm.SlaTotal) = await _metrics.SlaComplianceAsync(scope, periodStartUtc, end, null, ct);
    }

    /// <summary>Best / weakest: up to 5 each, never the same branch twice (with few branches the best get half, rounded up).</summary>
    private static void BuildRankings(ExecutiveHomeViewModel vm, List<BranchRow> rows)
    {
        var scored = rows.Where(r => r.LastScore.HasValue).ToList();
        var bestCount = Math.Min(ExecutiveHomeViewModel.RankSize, (scored.Count + 1) / 2);
        var worstCount = Math.Min(ExecutiveHomeViewModel.RankSize, scored.Count - bestCount);
        vm.Best = scored.OrderByDescending(r => r.LastScore).ThenBy(r => r.BranchName).Take(bestCount).ToList();
        vm.Worst = scored.Except(vm.Best).OrderBy(r => r.LastScore).ThenBy(r => r.BranchName).Take(worstCount).ToList();
    }

    private static void BuildCities(ExecutiveHomeViewModel vm, List<BranchRow> rows)
    {
        var unknown = CityName(null);
        var groups = rows.GroupBy(r => CityName(r.AreaRegion))
            .Select(g =>
            {
                var scores = g.Where(r => r.LastScore.HasValue).Select(r => r.LastScore!.Value).ToList();
                return new CityGroup
                {
                    Name = g.Key,
                    Average = scores.Count > 0 ? Math.Round(scores.Average(), 1) : null,
                    // worst first; branches with no scored result last (neutral «—» tiles)
                    Branches = g.OrderBy(r => r.LastScore.HasValue ? 0 : 1).ThenBy(r => r.LastScore).ThenBy(r => r.BranchName).ToList()
                };
            })
            .ToList();

        vm.Map = groups.OrderBy(g => g.Name == unknown ? 1 : 0).ThenByDescending(g => g.Branches.Count).ThenBy(g => g.Name).ToList();
        vm.CityPerformance = groups
            .OrderBy(g => g.Average.HasValue ? 0 : 1).ThenByDescending(g => g.Average).ThenBy(g => g.Name)
            .Select(g => new CityPerformance { Name = g.Name, Average = g.Average, Branches = g.Branches.Count })
            .ToList();
    }

    /// <summary>
    /// «يحتاج انتباهك» — at most 3, red before amber:
    /// (a) the worst branch in ScoreRating's High Risk band (below 75 as shown) [+ how many others];
    /// (b) high-severity overdue tickets: count + the most overdue one's days and branch;
    /// (a′) the biggest drop of ≥ 5 points vs the previous scored result among the other branches;
    /// (c) maintenance month-end projection above the month's budget.
    /// </summary>
    private async Task BuildAttentionAsync(ExecutiveHomeViewModel vm, List<BranchRow> rows, IReadOnlyCollection<int>? branchIds, CancellationToken ct)
    {
        var inv = CultureInfo.InvariantCulture;
        string N(decimal x) => x.ToString("0.#", inv);
        string Label(BranchRow r) => string.IsNullOrWhiteSpace(r.AreaRegion) ? r.BranchName : $"{r.BranchName} ({r.AreaRegion.Trim()})";
        var items = new List<AttentionItem>();

        // (a)
        var red = rows.Where(r => r.LastScore is { } s && ScoreRating.Of(s, 1).Tier == ScoreTier.HighRisk)
            .OrderBy(r => r.LastScore).ThenBy(r => r.BranchName).ToList();
        if (red.Count > 0)
        {
            var w = red[0];
            var dropped = w.ScoreDelta is { } d && d <= -ExecutiveHomeViewModel.DropPoints;
            var others = red.Count > 1 ? UiText.T("، و{0} فروع أخرى تحت {1}%", red.Count - 1, ScoreRating.AmberFrom) : string.Empty;
            items.Add(new AttentionItem
            {
                Tone = AttentionTone.Danger,
                BranchId = w.BranchId,
                Title = dropped
                    ? UiText.T("{0} هبط {1} نقطة", Label(w), N(-w.ScoreDelta!.Value))
                    : UiText.T("{0} عند {1}%", Label(w), N(w.LastScore!.Value)),
                Detail = (w.PreviousScore is { } prev
                    ? UiText.T("آخر تقييم {0}% (كان {1}%) — تحت {2}%", N(w.LastScore!.Value), N(prev), ScoreRating.AmberFrom)
                    : UiText.T("آخر تقييم {0}% — تحت {1}%", N(w.LastScore!.Value), ScoreRating.AmberFrom)) + others,
                Responsible = await ResponsibleAsync(Policies.ViewQualityDashboard, ct)
            });
        }

        // (b)
        var todayStartDt = vm.Today.ToDateTime(TimeOnly.MinValue);
        var highOverdue = ActiveBranchTickets(branchIds)
            .Where(t => t.Severity == SeverityLevel.High && t.DueDate != null && t.DueDate < todayStartDt && t.Status != TicketStatus.Closed);
        var highCount = await highOverdue.CountAsync(ct);
        if (highCount > 0)
        {
            var oldest = await highOverdue.OrderBy(t => t.DueDate).ThenBy(t => t.Id)
                .Select(t => new
                {
                    t.DueDate,
                    t.BranchId,
                    Branch = (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name)
                })
                .FirstAsync(ct);
            var lateDays = vm.Today.DayNumber - DateOnly.FromDateTime(oldest.DueDate!.Value).DayNumber;
            items.Add(new AttentionItem
            {
                Tone = AttentionTone.Danger,
                BranchId = oldest.BranchId,
                Title = UiText.T("{0} تذاكر عالية الخطورة متأخرة", highCount),
                Detail = UiText.T("أقدمها متأخرة {0} يوم — {1}.", lateDays, oldest.Branch),
                Responsible = await ResponsibleAsync(Policies.ValidateTickets, ct)
            });
        }

        // (a′)
        var drops = rows.Where(r => !red.Contains(r) && r.ScoreDelta is { } d && d <= -ExecutiveHomeViewModel.DropPoints)
            .OrderBy(r => r.ScoreDelta).ThenBy(r => r.BranchName).ToList();
        if (drops.Count > 0)
        {
            var w = drops[0];
            items.Add(new AttentionItem
            {
                Tone = AttentionTone.Warning,
                BranchId = w.BranchId,
                Title = UiText.T("{0} هبط {1} نقطة", Label(w), N(-w.ScoreDelta!.Value)),
                Detail = UiText.T("من {0}% إلى {1}% عن التقييم السابق", N(w.PreviousScore!.Value), N(w.LastScore!.Value))
                    + (drops.Count > 1 ? UiText.T("، و{0} فروع أخرى هبطت {1} نقاط أو أكثر", drops.Count - 1, N(ExecutiveHomeViewModel.DropPoints)) : string.Empty),
                Responsible = await ResponsibleAsync(Policies.ViewQualityDashboard, ct)
            });
        }

        // (c)
        if (vm.CanViewMaintenance && vm.MonthBudget is > 0 && vm.BudgetPercent is int spentPct
            && MaintenanceMetricsService.MonthEndProjection(vm.MonthSpend, vm.Today) is decimal projection && projection > vm.MonthBudget.Value)
        {
            var daysLeft = DateTime.DaysInMonth(vm.Today.Year, vm.Today.Month) - vm.Today.Day;
            items.Add(new AttentionItem
            {
                Tone = AttentionTone.Warning,
                Title = UiText.T("إنفاق الصيانة {0}% من ميزانية الشهر", spentPct),
                Detail = UiText.T("باقي {0} يوم في الشهر — المتوقع {1}% آخر الشهر.", daysLeft,
                    (int)Math.Round(projection / vm.MonthBudget.Value * 100)),
                Responsible = await ResponsibleAsync(Policies.ManageMaintenanceFinance, ct)
            });
        }

        vm.Attention = items.Take(ExecutiveHomeViewModel.MaxAttention).ToList();
    }

    private readonly Dictionary<string, string?> _responsible = new();

    /// <summary>Names of the active positions holding <paramref name="key"/> that have at least one active holder,
    /// joined with « / »; null (line hidden) when none.</summary>
    private async Task<string?> ResponsibleAsync(string key, CancellationToken ct)
    {
        if (_responsible.TryGetValue(key, out var cached))
            return cached;
        var positionIds = await _context.PositionPermissions
            .Where(p => p.PermissionKey == key && p.Position.IsActive)
            .Select(p => p.PositionId)
            .ToListAsync(ct);
        var held = positionIds.Count == 0 ? new List<int>() : await _userManager.Users
            .Where(u => u.IsActive && u.PositionId != null && positionIds.Contains(u.PositionId.Value))
            .Select(u => u.PositionId!.Value)
            .Distinct()
            .ToListAsync(ct);
        var names = held.Count == 0 ? new List<string>() : (await _context.Positions
                .Where(p => held.Contains(p.Id))
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
                .Select(p => new { p.Name, p.NameEn })
                .ToListAsync(ct))
            .Select(p => UiLanguage.Pick(p.Name, p.NameEn))
            .ToList();
        return _responsible[key] = names.Count > 0 ? string.Join(" / ", names) : null;
    }
}
