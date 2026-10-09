using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Builds the QualityManager-only Dashboard/Index (2026-09-29 redesign, docs/design/qm-dashboard).
/// Every number is an aggregate computed in SQL (GroupBy/Count/Average, correlated subqueries);
/// the only in-memory work is over already-small result sets (≤8 audits per branch, top-N lists).
///
/// Periods: the current period is the last N calendar days up to AppClock.Today (N = 1/7/30/90),
/// the previous period is the N days before it. Audit.VisitDate and Visit.ScheduledDate are
/// business-local calendar dates; Ticket.CreatedAt and TicketStatusLog.ChangedAt are UTC, so the
/// period edges are shifted by the current business-timezone offset for those.
///
/// 2026-09-30: split so the dashboard's filters can refresh one part without reloading the page
/// (DashboardController.QualityPart): BuildPeriodAsync = only what depends on ?range — the
/// compliance card (delta baseline + chart), the 4 KPIs and top violations (the KPIs were fixed to 30
/// days for a few hours on 2026-09-30, then put back on the filter on request); BuildBranchTableAsync =
/// only the branch table (?city). BuildAsync builds everything for the first page load, from the
/// same Load* methods.
/// </summary>
public interface IQualityDashboardService
{
    Task<QualityManagerDashboardViewModel> BuildAsync(ApplicationUser user, string? range, string? city, CancellationToken cancellationToken = default);
    Task<QualityManagerDashboardViewModel> BuildPeriodAsync(string? range, CancellationToken cancellationToken = default);
    Task<QualityManagerDashboardViewModel> BuildBranchTableAsync(string? range, string? city, CancellationToken cancellationToken = default);
}

public class QualityDashboardService : IQualityDashboardService
{
    private const int SparklineAudits = 8;
    private const int RepeatedNoStreak = 3;

    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IConfiguration _configuration;

    public QualityDashboardService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IConfiguration configuration)
    {
        _context = context;
        _userManager = userManager;
        _configuration = configuration;
    }

    /// <summary>
    /// Ticket counts/breakdowns only look at active branches — same scope as the old Home KPI
    /// (sum of BranchRowsQuery rows), so the number matches what CEO/Ops see. The approval list
    /// is deliberately NOT scoped: a Resolved ticket still needs a decision after its branch closes.
    /// </summary>
    private IQueryable<BranchAudit.Domain.Entities.Ticket> ActiveBranchTickets => _context.Tickets.Where(t => t.Branch.IsActive);

    public async Task<QualityManagerDashboardViewModel> BuildAsync(ApplicationUser user, string? range, string? city, CancellationToken ct = default)
    {
        var vm = NewModel(range);
        vm.UserName = user.FullName;

        await LoadComplianceAsync(vm, ct);
        await LoadTopViolationsAsync(vm, ct);
        await LoadKpisAsync(vm, ct);
        await LoadInsightsAsync(vm, vm.Today, ct);
        await LoadDecisionsAsync(vm, user.Id, vm.Today, ct);

        var rows = await BranchRowsQuery.BuildAsync(_context, _userManager, ct);
        await LoadBranchTableAsync(vm, rows, city, ct);
        await LoadNetworkAsync(vm, rows, ct);

        return vm;
    }

    public async Task<QualityManagerDashboardViewModel> BuildPeriodAsync(string? range, CancellationToken ct = default)
    {
        var vm = NewModel(range);
        await LoadComplianceAsync(vm, ct);
        await LoadKpisAsync(vm, ct);
        await LoadTopViolationsAsync(vm, ct);
        return vm;
    }

    public async Task<QualityManagerDashboardViewModel> BuildBranchTableAsync(string? range, string? city, CancellationToken ct = default)
    {
        var vm = NewModel(range);
        var rows = await BranchRowsQuery.BuildAsync(_context, _userManager, ct);
        await LoadBranchTableAsync(vm, rows, city, ct);
        return vm;
    }

    private QualityManagerDashboardViewModel NewModel(string? range)
    {
        range = QualityDashboardRanges.Normalize(range);
        return new QualityManagerDashboardViewModel
        {
            Today = AppClock.Today,
            IsMorning = AppClock.Now.Hour < 12,
            Range = range,
            RangeDays = QualityDashboardRanges.Days(range),
            ComplianceTarget = _configuration.GetValue<decimal?>("Dashboard:ComplianceTarget") ?? 85m
        };
    }

    /// <summary>
    /// Compliance card (2026-09-30 redefinition, user request): «مؤشر الامتثال العام» = the state of
    /// the whole network = the average of every active branch's LATEST audit score (same "latest" as
    /// the branch table's «آخر تقييم»: newest SubmittedAt, Id breaks ties). So the big number doesn't
    /// depend on ?range; the filter drives the comparison and the chart instead:
    /// - delta = now vs the same snapshot at the start of the selected period;
    /// - chart = the snapshot at the end of each day (week / 30 days; today → last 7 days) or of each
    ///   7-day bucket (quarter).
    /// A snapshot at time T = average over active branches of their latest audit submitted before T
    /// (branches with no audit yet are left out). All snapshots come from one SQL query.
    /// 2026-10-02: only audits whose template IncludeInScoring (AuditRules.Scored), on both sides of
    /// the "latest" test — an unscored audit never hides or replaces a scored one.
    /// </summary>
    private async Task LoadComplianceAsync(QualityManagerDashboardViewModel vm, CancellationToken ct)
    {
        var (bucketDays, buckets) = vm.Range switch
        {
            QualityDashboardRanges.Quarter => (7, 13),
            QualityDashboardRanges.Month => (1, 30),
            _ => (1, 7)   // week, and today (drawn as the last 7 days)
        };
        vm.TrendBucketDays = bucketDays;

        var utcOffset = TimeSpan.FromMinutes(Math.Round((AppClock.Now - DateTime.UtcNow).TotalMinutes));
        DateTime LocalMidnightUtc(DateOnly d) => d.ToDateTime(TimeOnly.MinValue) - utcOffset;

        // Chart points: the end of each bucket (= start of the next day, local), oldest first.
        var trendStart = vm.Today.AddDays(-(bucketDays * buckets - 1));
        var pointDates = Enumerable.Range(0, buckets).Select(b => trendStart.AddDays(b * bucketDays)).ToList();
        var pointEnds = pointDates.Select(d => LocalMidnightUtc(d.AddDays(bucketDays))).ToList();

        var now = DateTime.UtcNow.AddMinutes(1);
        var periodStartUtc = LocalMidnightUtc(vm.Today.AddDays(-(vm.RangeDays - 1)));
        var snapshotTimes = pointEnds.Append(now).Append(periodStartUtc).Distinct().ToList();

        // 2026-10-09: ScoredResults — a closed «زيارة مجمّعة» is one result (combined score), its parts never count.
        var scored = ScoredResults.OfActiveBranches(_context); // a variable, so EF can inline it inside the lambda below
        var snapshots = await scored
            .SelectMany(a => snapshotTimes
                .Where(t => a.SubmittedAt < t
                    && !scored.Any(b => b.BranchId == a.BranchId && b.SubmittedAt < t
                        && (b.SubmittedAt > a.SubmittedAt || (b.SubmittedAt == a.SubmittedAt && b.Id > a.Id))))
                .Select(t => new { T = t, a.TotalScore }))
            .GroupBy(x => x.T)
            .Select(g => new { T = g.Key, Avg = g.Average(x => x.TotalScore), Branches = g.Count() })
            .ToListAsync(ct);
        var byTime = snapshots.ToDictionary(s => s.T);

        if (byTime.TryGetValue(now, out var current))
        {
            vm.ComplianceScore = Math.Round(current.Avg, 1);
            vm.BranchesInIndex = current.Branches;
        }
        if (byTime.TryGetValue(periodStartUtc, out var atStart))
            vm.CompliancePrevious = Math.Round(atStart.Avg, 1);

        vm.ComplianceTrend = pointDates
            .Select((d, i) => new TrendPoint
            {
                Date = d,
                Score = byTime.TryGetValue(pointEnds[i], out var s) ? Math.Round(s.Avg, 1) : null
            })
            .ToList();
    }

    /// <summary>Top 5 negative answers in the period (follows ?range; IsChecked false = negative, YesNo and Count).
    /// Scored templates only (2026-10-02, AuditTemplate.IncludeInScoring).</summary>
    private async Task LoadTopViolationsAsync(QualityManagerDashboardViewModel vm, CancellationToken ct)
    {
        var (periodStartDt, periodEndDt, _) = LocalWindow(vm.Today, vm.RangeDays);

        var top = await _context.AuditAnswers
            .Where(ans => !ans.IsChecked && ans.Audit.Template.IncludeInScoring
                && ans.Audit.VisitDate >= periodStartDt && ans.Audit.VisitDate < periodEndDt)
            .GroupBy(ans => ans.QuestionId)
            .Select(g => new { QuestionId = g.Key, Count = g.Count(), Branches = g.Select(x => x.Audit.BranchId).Distinct().Count() })
            .OrderByDescending(x => x.Count).ThenByDescending(x => x.Branches).ThenBy(x => x.QuestionId)
            .Take(5)
            .ToListAsync(ct);
        var topIds = top.Select(t => t.QuestionId).ToList();
        var questions = await _context.AuditQuestions
            .Where(q => topIds.Contains(q.Id))
            .Select(q => new
            {
                q.Id,
                Text = (UiLanguage.IsEnglish && q.TextEn != null ? q.TextEn : q.Text),
                Category = (UiLanguage.IsEnglish && q.Category.NameEn != null ? q.Category.NameEn : q.Category.Name)
            })
            .ToDictionaryAsync(q => q.Id, ct);
        vm.TopViolations = top.Select(t => new TopViolationRow
        {
            QuestionId = t.QuestionId,
            Text = questions.GetValueOrDefault(t.QuestionId)?.Text ?? string.Empty,
            CategoryName = questions.GetValueOrDefault(t.QuestionId)?.Category ?? string.Empty,
            Count = t.Count,
            BranchCount = t.Branches
        }).ToList();
    }

    /// <summary>The 4 KPIs for the selected ?range (the period and the one before it).</summary>
    private async Task LoadKpisAsync(QualityManagerDashboardViewModel vm, CancellationToken ct)
    {
        var today = vm.Today;
        var days = vm.RangeDays;
        var periodStart = today.AddDays(-(days - 1));
        var (periodStartDt, periodEndDt, previousStartDt) = LocalWindow(today, days);

        var utcOffset = TimeSpan.FromMinutes(Math.Round((AppClock.Now - DateTime.UtcNow).TotalMinutes));
        var periodStartUtc = periodStartDt - utcOffset;
        var periodEndUtc = periodEndDt - utcOffset;
        var previousStartUtc = previousStartDt - utcOffset;
        var todayStartDt = today.ToDateTime(TimeOnly.MinValue);

        // ---- KPI: visits completed / planned in the period ----
        var visits = await _context.Visits.NotCancelled()
            .Where(v => v.ScheduledDate >= periodStart && v.ScheduledDate <= today)
            .GroupBy(v => 1)
            .Select(g => new { Total = g.Count(), Done = g.Count(v => v.IsCompleted) })
            .FirstOrDefaultAsync(ct);
        vm.VisitsPlanned = visits?.Total ?? 0;
        vm.VisitsCompleted = visits?.Done ?? 0;

        // ---- KPI: open tickets now vs. at the start of the period ----
        vm.OpenTickets = await ActiveBranchTickets
            .CountAsync(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected, ct);
        // مفتوحة وقتها = اتعملت قبل بداية الفترة، وآخر حالة ليها في السجل قبل البداية مش مقفولة/مرفوضة
        // (مفيش سجل خالص = لسه مفتوحة زي ما اتعملت).
        vm.OpenTicketsAtPeriodStart = await ActiveBranchTickets
            .Where(t => t.CreatedAt < periodStartUtc)
            .Select(t => t.StatusLogs
                .Where(l => l.ChangedAt < periodStartUtc)
                .OrderByDescending(l => l.ChangedAt).ThenByDescending(l => l.Id)
                .Select(l => (TicketStatus?)l.Status)
                .FirstOrDefault())
            .CountAsync(s => s == null || (s != TicketStatus.Closed && s != TicketStatus.Rejected), ct);

        // ---- KPI: overdue — same rule as Ticket.IsOverdue (a computed property EF can't translate) ----
        vm.OverdueTickets = await ActiveBranchTickets
            .CountAsync(t => t.DueDate != null && t.DueDate < todayStartDt && t.Status != TicketStatus.Closed, ct);
        vm.OverdueHighSeverity = await ActiveBranchTickets
            .CountAsync(t => t.DueDate != null && t.DueDate < todayStartDt && t.Status != TicketStatus.Closed
                && t.Severity == SeverityLevel.High, ct);

        // ---- KPI: average time to resolve (CreatedAt → first Resolved log), tickets resolved in the period ----
        // GroupBy على السجلات (مش subquery جوه Average) — SQL Server ما بيقبلش aggregate فوق subquery.
        var firstResolved = _context.TicketStatusLogs
            .Where(l => l.Status == TicketStatus.Resolved)
            .GroupBy(l => new { l.TicketId, l.Ticket.CreatedAt })
            .Select(g => new { g.Key.CreatedAt, ResolvedAt = g.Min(l => l.ChangedAt) });
        var avgHours = await firstResolved
            .Where(x => x.ResolvedAt >= periodStartUtc && x.ResolvedAt < periodEndUtc)
            .Select(x => (double?)EF.Functions.DateDiffHour(x.CreatedAt, x.ResolvedAt))
            .AverageAsync(ct);
        var avgHoursPrevious = await firstResolved
            .Where(x => x.ResolvedAt >= previousStartUtc && x.ResolvedAt < periodStartUtc)
            .Select(x => (double?)EF.Functions.DateDiffHour(x.CreatedAt, x.ResolvedAt))
            .AverageAsync(ct);
        vm.AvgResolutionDays = avgHours.HasValue ? Math.Round((decimal)avgHours.Value / 24m, 1) : null;
        vm.AvgResolutionDaysPrevious = avgHoursPrevious.HasValue ? Math.Round((decimal)avgHoursPrevious.Value / 24m, 1) : null;
    }

    /// <summary>The last <paramref name="days"/> calendar days up to today (local dates): start, exclusive end, previous period start.</summary>
    private static (DateTime Start, DateTime End, DateTime PreviousStart) LocalWindow(DateOnly today, int days)
    {
        var start = today.AddDays(-(days - 1));
        return (start.ToDateTime(TimeOnly.MinValue),
                today.AddDays(1).ToDateTime(TimeOnly.MinValue),
                start.AddDays(-days).ToDateTime(TimeOnly.MinValue));
    }

    private async Task LoadInsightsAsync(QualityManagerDashboardViewModel vm, DateOnly today, CancellationToken ct)
    {
        // 1) سؤال اتقال عليه "لا" في آخر 3 زيارات متتالية لنفس الفرع (السؤال لازم يكون موجود في
        //    التلاتة). لو فيه أكتر من واحد: الأكتر "لا" على مستوى الشبكة كلها في آخر 3 زيارات.
        var lastAudits = BranchRowsQuery.LatestAuditsPerBranch(_context, RepeatedNoStreak);
        var repeated = await _context.AuditAnswers
            .Where(ans => lastAudits.Any(a => a.Id == ans.AuditId))
            .GroupBy(ans => new { ans.Audit.BranchId, ans.QuestionId })
            .Select(g => new { g.Key.BranchId, g.Key.QuestionId, Total = g.Count(), Negative = g.Count(x => !x.IsChecked) })
            .Where(x => x.Total >= RepeatedNoStreak && x.Negative == x.Total)
            .OrderBy(x => x.BranchId).ThenBy(x => x.QuestionId)
            .ToListAsync(ct);
        if (repeated.Count > 0)
        {
            var pick = repeated
                .GroupBy(r => r.QuestionId)
                .OrderByDescending(g => g.Count())
                .First().First();
            var info = await _context.AuditQuestions
                .Where(q => q.Id == pick.QuestionId)
                .Select(q => new
                {
                    Text = (UiLanguage.IsEnglish && q.TextEn != null ? q.TextEn : q.Text),
                    Branch = _context.Branches.Where(b => b.Id == pick.BranchId)
                        .Select(b => (UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name)).FirstOrDefault()
                })
                .FirstOrDefaultAsync(ct);
            if (info is not null)
                vm.RepeatedViolation = new RepeatedViolationInsight
                {
                    BranchId = pick.BranchId,
                    BranchName = info.Branch ?? string.Empty,
                    QuestionText = info.Text,
                    Times = RepeatedNoStreak
                };
        }

        // 2) قسم عنده ≥N تذاكر مهلتها خلال 48 ساعة ولسه ما اتحلتش (DueDate بيتحط بس في التذاكر اليدوية).
        var threshold = _configuration.GetValue<int?>("Dashboard:DueSoonDeptThreshold") ?? 3;
        var fromDt = today.ToDateTime(TimeOnly.MinValue);
        var toDt = today.AddDays(2).ToDateTime(TimeOnly.MaxValue);
        vm.DueSoonDepartment = await ActiveBranchTickets
            .Where(t => t.AssignedToDepartmentId != null && t.DueDate != null && t.DueDate >= fromDt && t.DueDate <= toDt
                && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .GroupBy(t => new
            {
                Id = t.AssignedToDepartmentId!.Value,
                Name = (UiLanguage.IsEnglish && t.AssignedToDepartment!.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment!.Name)
            })
            .Select(g => new DueSoonDepartmentInsight { DepartmentId = g.Key.Id, DepartmentName = g.Key.Name, Count = g.Count() })
            .Where(x => x.Count >= threshold)
            .OrderByDescending(x => x.Count)
            .FirstOrDefaultAsync(ct);

        // 3) أكبر تحسن بين آخر تقييم والتقييم اللي قبله (≤2 صف لكل فرع).
        var lastTwo = await BranchRowsQuery.LatestAuditsPerBranch(_context, 2)
            .Select(a => new { a.BranchId, a.Id, a.IsGroup, a.SubmittedAt, a.TotalScore })
            .ToListAsync(ct);
        // 2026-10-09: scored results have no Branch navigation — names in one lookup.
        var improvedBranchIds = lastTwo.Select(a => a.BranchId).Distinct().ToList();
        var branchNames = (await _context.Branches
                .Where(b => improvedBranchIds.Contains(b.Id))
                .Select(b => new { b.Id, b.Name, b.NameEn })
                .ToListAsync(ct))
            .ToDictionary(b => b.Id, b => UiLanguage.Pick(b.Name, b.NameEn));
        var best = lastTwo
            .GroupBy(a => a.BranchId)
            .Where(g => g.Count() == 2)
            .Select(g =>
            {
                var ordered = g.OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id).ToList();
                return new ImprovedBranchInsight
                {
                    BranchId = g.Key,
                    BranchName = branchNames.GetValueOrDefault(g.Key, string.Empty),
                    AuditId = ordered[0].Id,
                    IsGroup = ordered[0].IsGroup,
                    Delta = Math.Round(ordered[0].TotalScore - ordered[1].TotalScore, 1)
                };
            })
            .Where(x => x.Delta > 0)
            .OrderByDescending(x => x.Delta)
            .FirstOrDefault();
        vm.ImprovedBranch = best;
    }

    private async Task LoadDecisionsAsync(QualityManagerDashboardViewModel vm, string userId, DateOnly today, CancellationToken ct)
    {
        // ---- Tickets waiting for approval (Resolved), oldest resolution first ----
        // 2026-10-06 (maintenance phase 2): a ticket with a work order is Resolved at stage 7 too, but only
        // becomes a QM decision at stage 8 (after the branch confirmed). Tickets without one: unchanged.
        // 2026-10-07: the rule now lives in ClosureQueue (shared with «صندوق القرارات»).
        var pendingQuery = ClosureQueue.AwaitingClosure(_context);
        vm.PendingApprovalsTotal = await pendingQuery.CountAsync(ct);
        var pending = await pendingQuery
            .Select(t => new
            {
                t.Id,
                t.Severity,
                t.Description,
                t.CreatedAt,
                TypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                BranchName = (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name),
                ResolvedAt = t.StatusLogs.Where(l => l.Status == TicketStatus.Resolved).Max(l => (DateTime?)l.ChangedAt),
                ResolvedById = t.StatusLogs.Where(l => l.Status == TicketStatus.Resolved)
                    .OrderByDescending(l => l.ChangedAt).Select(l => l.ChangedById).FirstOrDefault()
            })
            .OrderBy(x => x.ResolvedAt ?? x.CreatedAt).ThenBy(x => x.Id)
            .Take(5)
            .ToListAsync(ct);
        var resolverIds = pending.Where(p => p.ResolvedById != null).Select(p => p.ResolvedById!).Distinct().ToList();
        var resolverNames = await _userManager.Users
            .Where(u => resolverIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        vm.PendingApprovals = pending.Select(p => new PendingApprovalRow
        {
            TicketId = p.Id,
            Severity = p.Severity.ToString(),
            Title = string.IsNullOrWhiteSpace(p.Description) ? p.TypeName : p.Description!,
            BranchName = p.BranchName,
            ResolvedAt = p.ResolvedAt,
            ResolvedByName = p.ResolvedById != null ? resolverNames.GetValueOrDefault(p.ResolvedById) : null
        }).ToList();

        // ---- Sent tasks — the exact rows of Tasks/Sent ----
        var sent = await SentTasksQuery.BuildAsync(_context, _userManager, userId, ct);
        vm.SentTasksTotal = sent.Count;
        vm.SentTasksOverdue = sent.Count(r => r.IsOverdue);
        vm.SentTasks = sent.Take(4).ToList();

        // ---- Today's visits (all supervisors). Visit has no time-of-day, so: by branch name ----
        var todays = await _context.Visits.NotCancelled()
            .Where(v => v.ScheduledDate == today)
            .Select(v => new
            {
                v.Id,
                v.SupervisorId,
                v.IsCompleted,
                v.AuditId,
                Score = v.Audit != null ? (decimal?)v.Audit.TotalScore : null,
                BranchName = (UiLanguage.IsEnglish && v.Branch.NameEn != null ? v.Branch.NameEn : v.Branch.Name),
                TemplateName = (UiLanguage.IsEnglish && v.Template.NameEn != null ? v.Template.NameEn : v.Template.Name)
            })
            .OrderBy(v => v.BranchName).ThenBy(v => v.Id)
            .ToListAsync(ct);
        var supervisorIds = todays.Select(v => v.SupervisorId).Distinct().ToList();
        var supervisorNames = await _userManager.Users
            .Where(u => supervisorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        vm.TodayVisits = todays.Select(v => new TodayVisitRow
        {
            VisitId = v.Id,
            BranchName = v.BranchName,
            TemplateName = v.TemplateName,
            SupervisorName = supervisorNames.GetValueOrDefault(v.SupervisorId, UiText.T("غير معروف")),
            IsCompleted = v.IsCompleted,
            AuditId = v.AuditId,
            Score = v.Score
        }).ToList();
    }

    /// <summary>Branch table (BranchRowsQuery = the old BuildBranchRowsAsync) + sparklines, filtered by ?city.</summary>
    private async Task LoadBranchTableAsync(QualityManagerDashboardViewModel vm, List<BranchRow> rows, string? city, CancellationToken ct)
    {
        vm.Cities = rows.Where(r => !string.IsNullOrWhiteSpace(r.AreaRegion))
            .Select(r => r.AreaRegion!).Distinct().OrderBy(c => c).ToList();
        vm.City = city is not null && vm.Cities.Contains(city) ? city : null;

        var trendAudits = await BranchRowsQuery.LatestAuditsPerBranch(_context, SparklineAudits)
            .Select(a => new { a.BranchId, a.Id, a.SubmittedAt, a.TotalScore })
            .ToListAsync(ct);
        var trendByBranch = trendAudits
            .GroupBy(a => a.BranchId)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.SubmittedAt).ThenBy(a => a.Id).Select(a => a.TotalScore).ToList());

        vm.Branches = rows
            .Where(r => vm.City is null || r.AreaRegion == vm.City)
            .OrderByDescending(r => r.LastScore.HasValue).ThenByDescending(r => r.LastScore)
            .Select(r => new QmBranchRow { Row = r, Trend = trendByBranch.GetValueOrDefault(r.BranchId) ?? new List<decimal>() })
            .ToList();
    }

    /// <summary>Open tickets by severity/department + the heatmap — no filter touches these.</summary>
    private async Task LoadNetworkAsync(QualityManagerDashboardViewModel vm, List<BranchRow> rows, CancellationToken ct)
    {
        // ---- Open tickets by severity + by responsible department ----
        var openTickets = ActiveBranchTickets.Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);
        var bySeverity = await openTickets
            .GroupBy(t => t.Severity)
            .Select(g => new { Severity = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Severity, x => x.Count, ct);
        vm.OpenHigh = bySeverity.GetValueOrDefault(SeverityLevel.High);
        vm.OpenMedium = bySeverity.GetValueOrDefault(SeverityLevel.Medium);
        vm.OpenLow = bySeverity.GetValueOrDefault(SeverityLevel.Low);

        var byDepartment = await openTickets
            .GroupBy(t => t.AssignedToDepartment == null ? null
                : (UiLanguage.IsEnglish && t.AssignedToDepartment.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment.Name))
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        // التذاكر اللي مالهاش قسم مسؤول بيحلها الفرع نفسه (TicketHandlerService).
        vm.OpenByDepartment = byDepartment
            .Select(x => new CategoryCount { Name = x.Name ?? UiText.T("الفرع"), Count = x.Count })
            .OrderByDescending(x => x.Count)
            .ToList();

        // ---- Heatmap: each active branch's latest audit, per category ----
        // 2026-10-09: the latest scored RESULT per branch; a «زيارة مجمّعة» contributes the category scores of
        // its scored parts (a category belongs to one template, so these are the group's category scores).
        var latest = await BranchRowsQuery.LatestAuditsPerBranch(_context, 1)
            .Select(a => new { a.Id, a.IsGroup, a.BranchId })
            .ToListAsync(ct);
        var auditIdsByResult = await ScoredResults.AuditIdsAsync(_context, latest.Select(a => (a.IsGroup, a.Id)), ct);
        var resultByAuditId = latest
            .SelectMany(r => (auditIdsByResult.GetValueOrDefault((r.IsGroup, r.Id)) ?? new List<int>()).Select(auditId => (auditId, r)))
            .ToDictionary(x => x.auditId, x => x.r);
        var heatmapAuditIds = resultByAuditId.Keys.ToList();
        var cells = (await _context.AuditCategoryScores
                .Where(s => heatmapAuditIds.Contains(s.AuditId))
                .Select(s => new
                {
                    s.AuditId,
                    s.Score,
                    s.Category.Order,
                    Name = (UiLanguage.IsEnglish && s.Category.NameEn != null ? s.Category.NameEn : s.Category.Name)
                })
                .ToListAsync(ct))
            .Select(s => new
            {
                resultByAuditId[s.AuditId].BranchId,
                AuditId = resultByAuditId[s.AuditId].Id,
                resultByAuditId[s.AuditId].IsGroup,
                s.Score,
                s.Order,
                s.Name
            })
            .ToList();
        // الأعمدة = اتحاد الفئات بالاسم (قوالب مختلفة ممكن يكون ليها فئات مختلفة)، بترتيبها في القالب.
        vm.HeatmapCategories = cells
            .GroupBy(c => c.Name)
            .OrderBy(g => g.Min(c => c.Order)).ThenBy(g => g.Key)
            .Select(g => g.Key)
            .ToList();
        var branchNameById = rows.ToDictionary(r => r.BranchId, r => r.BranchName);
        var scoreById = rows.ToDictionary(r => r.BranchId, r => r.LastScore);
        vm.Heatmap = cells
            .GroupBy(c => new { c.BranchId, c.AuditId, c.IsGroup })
            .Select(g => new HeatmapRow
            {
                BranchId = g.Key.BranchId,
                AuditId = g.Key.AuditId,
                IsGroup = g.Key.IsGroup,
                BranchName = branchNameById.GetValueOrDefault(g.Key.BranchId, string.Empty),
                Cells = g.GroupBy(c => c.Name).ToDictionary(x => x.Key, x => Math.Round(x.Average(c => c.Score), 0))
            })
            .OrderByDescending(r => scoreById.GetValueOrDefault(r.BranchId))
            .ToList();
    }
}
