using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Dashboard (DashboardController) — the cross-branch Home page + Admin hub
// (QualityManager-only), plus the Branch Manager's own single-branch home dashboard
// (BranchHomeViewModel, added 2026-09-15). Not a CRUD resource itself (it aggregates counts from
// Branches/Audits/Tickets), so it stays its own small controller rather than being forced into
// one of the resource controllers below. ----

public class DashboardViewModel
{
    public List<BranchRow> Rows { get; set; } = new();

    public int TotalBranches { get; set; }
    public int OpenTicketsCount { get; set; }
    public int HighSeverityOpenTicketsCount { get; set; }
    public decimal? AverageScore { get; set; }

    /// <summary>
    /// Company-wide open tickets grouped by TicketType, highest count first (2026-09-16) — feeds
    /// the QualityManager-only donut on the Home page (Dashboard/Index), the same shape/rule
    /// (folds anything past the top 7 into "أخرى") as BranchHomeViewModel.CategoryBreakdown, just
    /// without the branch filter.
    /// </summary>
    public List<CategoryCount> CategoryBreakdown { get; set; } = new();

    /// <summary>
    /// Company-wide open tickets grouped by Branch.City ("غير محدد" for branches with no city set),
    /// highest count first (2026-09-16) — feeds the OperationsManager/MaintenanceManager-only
    /// "بالمنطقة" ranking on the Home page. Closest real equivalent to the reference design's
    /// "issues by region" view; there is no separate Area/Region entity in this app today.
    /// </summary>
    public List<CategoryCount> RegionBreakdown { get; set; } = new();

    /// <summary>
    /// Company-wide average audit score over time (2026-09-19 charts pass) — one point per
    /// distinct visit-date that has at least one submitted Audit (any branch), averaging that
    /// date's audits, oldest first. Up to the last 15 such dates. Distinct from AverageScore
    /// above (which averages each branch's single latest score) — this is a real time series,
    /// not a snapshot, so the two numbers won't match and shouldn't be conflated.
    /// </summary>
    public List<PerformancePoint> ScoreTrend { get; set; } = new();

    /// <summary>The 10 most recently submitted audits across every branch, newest first
    /// (2026-09-19 charts pass) — feeds the "أحدث عمليات التدقيق" table on the Home page.</summary>
    public List<RecentAuditRow> RecentAudits { get; set; } = new();

    // Score tiers: ScoreRating (2026-10-01). 2 decimals = how these values render (raw decimal(5,2)
    // scores / averages already rounded to 1–2 decimals), so the color matches the shown number.
    public string AverageScoreCssClass => AverageScore is { } s ? ScoreRating.Of(s, 2).CssClass : "score-mid";
}

public class AdminViewModel
{
    public int TotalBranches { get; set; }
    public int TotalTemplates { get; set; }
    /// <summary>Active ticket types — the «أنواع التذاكر» hub card (2026-10-02).</summary>
    public int TotalTicketTypes { get; set; }
    public int TotalSupervisors { get; set; }

    /// <summary>Total AspNetUsers rows, any role — shown on the new "الموظفون" admin hub card (2026-09-15).</summary>
    public int TotalEmployees { get; set; }

    /// <summary>Total Department rows (any active state) — shown on the "الأقسام" admin hub card (2026-09-16).</summary>
    public int TotalDepartments { get; set; }

    /// <summary>Total Invoice rows — shown on the "الفواتير" admin hub card (2026-09-19).</summary>
    public int TotalInvoices { get; set; }

    /// <summary>Current company logo (CompanySettings.LogoUrl), or null — previewed in the "شعار الشركة" section (2026-09-26).</summary>
    public string? LogoUrl { get; set; }

    /// <summary>Current PDF watermark (CompanySettings.WatermarkUrl), or null — "علامة مائية للتقارير" section (2026-09-26).</summary>
    public string? WatermarkUrl { get; set; }

    /// <summary>Saved watermark opacity in percent (2026-09-26) — drives the slider and the preview.</summary>
    public int WatermarkOpacityPercent { get; set; } = 30;

    /// <summary>CompanySettings.ShowNextVisitToBranchManager (2026-10-02) — «صفحة مدير الفرع» section.</summary>
    public bool ShowNextVisitToBranchManager { get; set; }

    /// <summary>CompanySettings.AllowAuditRevisit (2026-10-09, TEMPORARY) — «إعادة الزيارة (مؤقت)» card.</summary>
    public bool AllowAuditRevisit { get; set; }

    /// <summary>CompanySettings.CompanyName (2026-10-02) — «اسم الشركة» section (used in WhatsApp onboarding messages).</summary>
    public string? CompanyName { get; set; }

    /// <summary>
    /// Branches with no BranchManager-role user's ManagedBranchId pointing at them (2026-09-19).
    /// Every branch is now required to have a manager going forward (BranchesController.Create/
    /// Update both enforce it), but a branch created before that rule existed could still have
    /// none — this surfaces a warning banner on the admin hub instead of silently hiding the gap.
    /// See Branches/Index.cshtml for the equivalent per-row warning badge.
    /// </summary>
    public int UnassignedBranchesCount { get; set; }
}

public class BranchRow
{
    public int BranchId { get; set; }

    public string BranchName { get; set; } = string.Empty;

    /// <summary>Branch.City, shown as the branch's area/region.</summary>
    public string? AreaRegion { get; set; }

    /// <summary>Full name of the BranchManager-role user whose ManagedBranchId points at this branch, if any.</summary>
    public string? BranchManagerName { get; set; }

    /// <summary>
    /// PhoneNumber of the same BranchManager-role user, if any — contact line + call button on the
    /// «مراقبة الفروع» cards (Dashboard/BranchesOverview). 2026-10-02: replaced BranchManagerEmail,
    /// which the 2026-09-15 card view showed.
    /// </summary>
    public string? BranchManagerPhone { get; set; }

    /// <summary>Branch.Code (2026-10-02, branch monitor cards).</summary>
    public string? BranchCode { get; set; }

    public decimal? LastScore { get; set; }

    /// <summary>Id of the branch's most recent submitted Audit, if any — links to VisitsController.Details.</summary>
    public int? LastAuditId { get; set; }

    /// <summary>2026-10-09: set instead of LastAuditId when the latest scored result is a «زيارة مجمّعة» (ScoredResults).</summary>
    public int? LastVisitGroupId { get; set; }

    /// <summary>VisitDate of the branch's most recent submitted Audit, if any.</summary>
    public DateTime? LastVisitDate { get; set; }

    public int OpenTicketsCount { get; set; }

    /// <summary>
    /// Score of the scored audit before LastAuditId (2026-10-02, branch monitor delta arrow);
    /// null when the branch has fewer than two scored audits.
    /// </summary>
    public decimal? PreviousScore { get; set; }

    public decimal? ScoreDelta => LastScore is { } last && PreviousScore is { } prev ? last - prev : null;

    /// <summary>Pending WorkTasks whose BranchId is this branch (2026-10-02, branch monitor).</summary>
    public int OpenTasksCount { get; set; }

    /// <summary>Calendar days from LastVisitDate to AppClock.Today; null = never visited (scored audits only).</summary>
    public int? DaysSinceLastVisit { get; set; }

    public string ScoreCssClass => LastScore is { } s ? ScoreRating.Of(s, 2).CssClass : "score-bad";
}

/// <summary>
/// «مراقبة الفروع» (Dashboard/BranchesOverview, redesigned 2026-10-02 — was the 2026-09-15 plain
/// card list): one monitor card per active branch plus the KPI row. Rows come from the same
/// BranchRowsQuery as the Home table.
/// </summary>
public class BranchesOverviewViewModel
{
    /// <summary>A branch whose last visit is more than this many days ago (or never) is "late".</summary>
    public const int LateVisitDays = 30;

    public List<BranchRow> Branches { get; set; } = new();

    /// <summary>Department managers only (TasksController.Create's rule) — shows the task buttons.</summary>
    public bool CanCreateTasks { get; set; }

    /// <summary>The caller passes Policies.ViewAnyVisit, so audit report links (Audits/Details) are shown.</summary>
    public bool CanViewReports { get; set; }

    /// <summary>2026-10-02: «آخر امتحان» of each branch's current manager (released results only; read-only,
    /// never part of any score). Key = branch id.</summary>
    public Dictionary<int, LastExamResult> LastExamByBranch { get; set; } = new();

    public decimal? AverageScore => Scored.Count > 0 ? Scored.Average(b => b.LastScore!.Value) : null;

    /// <summary>Mean of the per-branch change vs the previous audit, over branches that have both.</summary>
    public decimal? AverageDelta => Branches.Where(b => b.ScoreDelta.HasValue).Select(b => b.ScoreDelta!.Value).ToList() is { Count: > 0 } d
        ? d.Average() : null;

    /// <summary>Last score in ScoreRating's HighRisk tier (below 75 as displayed — the cards show whole numbers).</summary>
    public int NeedsFollowUpCount => Scored.Count(b => ScoreRating.Of(b.LastScore!.Value, 0).Tier == ScoreTier.HighRisk);

    public int LateVisitCount => Branches.Count(IsLate);

    public static bool IsLate(BranchRow b) => b.DaysSinceLastVisit is null or > LateVisitDays;

    /// <summary>Distinct cities for the segmented filter (a branch without a city only shows under «الكل»).</summary>
    public List<string> Cities => Branches.Select(b => b.AreaRegion?.Trim()).Where(c => !string.IsNullOrEmpty(c))
        .Select(c => c!).Distinct().OrderBy(c => c).ToList();

    private List<BranchRow> Scored => Branches.Where(b => b.LastScore.HasValue).ToList();
}

/// <summary>
/// 2026-10-02: Dashboard/Branch/{id} — one branch's profile, opened from «مراقبة الفروع». Top: branch
/// info, last score, manager, KPI tiles, score trend. Bottom: the branch's visits, built by
/// VisitListQuery with BranchId forced to this branch (<see cref="Visits"/>).
/// </summary>
public class BranchProfileViewModel
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? BranchCode { get; set; }
    public string? City { get; set; }
    public string? Address { get; set; }

    // Last + previous scored audit (AuditRules.Scored), newest SubmittedAt first — same rule as the card.
    public decimal? LastScore { get; set; }
    public decimal? PreviousScore { get; set; }
    public decimal? ScoreDelta => LastScore.HasValue && PreviousScore.HasValue ? LastScore - PreviousScore : null;
    public int? LastScoredAuditId { get; set; }

    /// <summary>2026-10-09: set instead of LastScoredAuditId when the latest scored result is a «زيارة مجمّعة».</summary>
    public int? LastScoredVisitGroupId { get; set; }

    public string? ManagerName { get; set; }
    public string? ManagerPhone { get; set; }

    /// <summary>2026-10-02: the manager's latest released exam result («آخر امتحان»), read-only.</summary>
    public LastExamResult? LastExam { get; set; }
    public string? ManagerEmail { get; set; }

    // KPI tiles. "Period" = the visits filter's period (last N days; "all" = no limit).
    public decimal? PeriodAverageScore { get; set; }
    public int PeriodScoredAuditsCount { get; set; }
    public int PeriodCompletedVisits { get; set; }

    /// <summary>Latest submitted audit of any template (a visit, not a score).</summary>
    public DateTime? LastVisitDate { get; set; }
    public int? LastVisitAuditId { get; set; }

    /// <summary>Earliest VisitQueries.UpcomingForBranch visit (today or later, not completed/cancelled).</summary>
    public DateOnly? NextVisitDate { get; set; }
    public int OpenTicketsCount { get; set; }
    public int OpenTasksCount { get; set; }

    /// <summary>Last up to 10 scored audits, oldest first.</summary>
    public List<PerformancePoint> Trend { get; set; } = new();

    /// <summary>The visits list (+ filter dropdowns and the "زيارة جديدة" modal options).</summary>
    public VisitsIndexViewModel Visits { get; set; } = new();

    public bool CanCreateTasks { get; set; }
    public bool CanViewReports { get; set; }

    /// <summary>Policies.ManageVisits — schedule/edit/cancel visits and export (VisitsController's policy).</summary>
    public bool CanManageVisits { get; set; }

    /// <summary>2026-10-08: Policies.CreateTickets (QualityManager / OperationsManager here) — «فتح تذكرة» → Tickets/Create?branchId.</summary>
    public bool CanCreateTickets { get; set; }

    /// <summary>Back link to «مراقبة الفروع» with its filters (a local URL; validated by the controller).</summary>
    public string ReturnUrl { get; set; } = string.Empty;
}

/// <summary>
/// Supervisor's own home dashboard (2026-09-16, matches the shape of BranchHomeViewModel /
/// AdminViewModel — each role's landing page gets its own small view model). All figures are
/// computed straight from this supervisor's own Audits/ScheduledVisits rows — no due-date or
/// "task" concept exists in the data model, so unlike the reference mockup's "مهام" tiles, these
/// are strictly visit/audit-shaped: active branches, visits this month, upcoming scheduled
/// visits, and a smoothed recent average score (same "last up to 10 audits" convention as
/// BranchHomeViewModel.BranchHealthScore).
///
/// 2026-09-19 visits/scheduling rework: ActiveBranchesCount/UpcomingVisitsCount replace the old
/// AssignedBranchesCount/RemainingTodayCount, which were both derived from SupervisorBranch —
/// now that a supervisor can visit any active branch (no more SupervisorBranch restriction),
/// "branches assigned to you" and "assigned branches not yet visited today" no longer mean
/// anything; every supervisor's SupervisorBranch rows are effectively frozen/stale from before
/// this change, so showing them here would have been actively misleading.
/// </summary>
public class SupervisorHomeViewModel
{
    /// <summary>Total active branches — every one of them is visitable by this supervisor.</summary>
    public int ActiveBranchesCount { get; set; }
    public int VisitsThisMonthCount { get; set; }

    /// <summary>Total upcoming (not completed, today-or-later) scheduled visits — may be more
    /// than UpcomingVisits.Count below, which is capped at 5 for the preview list.</summary>
    public int UpcomingVisitsCount { get; set; }

    /// <summary>Average TotalScore across this supervisor's most recent submitted audits (up to
    /// 10, any branch) — null if they haven't submitted any audit yet.</summary>
    public decimal? RecentAverageScore { get; set; }

    /// <summary>How many audits fed RecentAverageScore (1–10) — shown as a caption, same reason
    /// as BranchHomeViewModel.AuditsConsideredForHealth.</summary>
    public int AuditsConsideredForAverage { get; set; }

    /// <summary>The 5 most recently submitted visits, newest first.</summary>
    public List<VisitRow> RecentVisits { get; set; } = new();

    /// <summary>Up to 5 upcoming (not completed, today-or-later) scheduled visits, soonest
    /// first (2026-09-19 visits/scheduling rework) — "عرض الكل" links to Visits/Calendar for
    /// the rest.</summary>
    public List<ScheduledVisitRow> UpcomingVisits { get; set; } = new();

    public string AverageScoreCssClass => RecentAverageScore is { } s ? ScoreRating.Of(s, 2).CssClass : "score-mid";
}

public class PerformancePoint
{
    public DateTime Date { get; set; }
    public decimal Score { get; set; }
}

public class CategoryCount
{
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
}

/// <summary>One row of the Home page's "أحدث عمليات التدقيق" (recent audits) table — 2026-09-19.</summary>
public class RecentAuditRow
{
    public int AuditId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public DateTime VisitDate { get; set; }
    public decimal TotalScore { get; set; }

    public string ScoreCssClass => ScoreRating.Of(TotalScore, 2).CssClass;
}

/// <summary>One day's visit count — feeds Supervisor's "الزيارات خلال آخر 7 أيام" bar chart (2026-09-19).</summary>
public class DailyVisitCount
{
    public DateOnly Date { get; set; }
    public int Count { get; set; }
}
