namespace BranchAudit.WebApi.Models;

// ---- Dashboard/Index for QualityManager only (2026-09-29 redesign, docs/design/qm-dashboard) —
// built by QualityDashboardService, rendered by Views/Dashboard/_QualityManagerDashboard.cshtml.
// CEO/Operations/Maintenance keep DashboardViewModel + the old Index markup. ----

public class QualityManagerDashboardViewModel
{
    // ---- Header / filters ----
    public string UserName { get; set; } = string.Empty;
    public DateOnly Today { get; set; }
    public bool IsMorning { get; set; }

    /// <summary>Query-string key of the selected period: today / week / month / quarter.</summary>
    public string Range { get; set; } = QualityDashboardRanges.Month;
    public int RangeDays { get; set; }

    /// <summary>Selected Branch.City for the branch table (?city=), null = all.</summary>
    public string? City { get; set; }
    public List<string> Cities { get; set; } = new();

    /// <summary>Dashboard:ComplianceTarget from appsettings (default 85).</summary>
    public decimal ComplianceTarget { get; set; }

    // ---- Hero (2026-09-30: network state = average of each active branch's latest audit) ----
    public decimal? ComplianceScore { get; set; }

    /// <summary>The same snapshot at the start of the selected period (the delta's baseline).</summary>
    public decimal? CompliancePrevious { get; set; }
    public decimal? ComplianceDelta => ComplianceScore.HasValue && CompliancePrevious.HasValue ? ComplianceScore - CompliancePrevious : null;

    /// <summary>How many active branches have at least one audit (= how many are averaged).</summary>
    public int BranchesInIndex { get; set; }

    /// <summary>
    /// Compliance chart series for the selected ?range, oldest first (2026-09-30: follows the
    /// filter): daily for week/month (today → last 7 days), 7-day buckets for the quarter.
    /// Score null = no audit in that bucket.
    /// </summary>
    public List<TrendPoint> ComplianceTrend { get; set; } = new();
    public int TrendBucketDays { get; set; } = 1;

    // ---- KPIs ----
    public int VisitsCompleted { get; set; }
    public int VisitsPlanned { get; set; }
    public int VisitsPercent => VisitsPlanned == 0 ? 0 : (int)Math.Round(100.0 * VisitsCompleted / VisitsPlanned);

    public int OpenTickets { get; set; }
    public int OpenTicketsAtPeriodStart { get; set; }

    public int OverdueTickets { get; set; }
    public int OverdueHighSeverity { get; set; }

    public decimal? AvgResolutionDays { get; set; }
    public decimal? AvgResolutionDaysPrevious { get; set; }

    // ---- Notes (rule-based) ----
    public RepeatedViolationInsight? RepeatedViolation { get; set; }
    public DueSoonDepartmentInsight? DueSoonDepartment { get; set; }
    public ImprovedBranchInsight? ImprovedBranch { get; set; }
    public bool HasInsights => RepeatedViolation is not null || DueSoonDepartment is not null || ImprovedBranch is not null;

    // ---- Needs your decision ----
    public List<PendingApprovalRow> PendingApprovals { get; set; } = new();
    public int PendingApprovalsTotal { get; set; }
    public List<SentTaskRow> SentTasks { get; set; } = new();
    public int SentTasksTotal { get; set; }
    public int SentTasksOverdue { get; set; }
    public List<TodayVisitRow> TodayVisits { get; set; } = new();

    /// <summary>
    /// 2026-10-07: «صندوق القرارات» (quotations, invoices, closing — no «دفع» for the QM). Replaces the «تذاكر بانتظار
    /// اعتمادك» card on the page; set by DashboardController.Index (null on the partial-refresh endpoints).
    /// </summary>
    public DecisionInboxModel? DecisionInbox { get; set; }

    /// <summary>
    /// Section badge = everything in «صندوق القرارات» (= the sum of its tabs). 2026-10-12: overdue sent tasks are no
    /// longer added here (the badge read 4 while the tabs summed to 1) — they show on the «المهام المرسلة» card instead.
    /// </summary>
    public int DecisionsTotal => DecisionInbox?.Total ?? PendingApprovalsTotal;

    // ---- Network performance ----
    public List<QmBranchRow> Branches { get; set; } = new();
    public int OpenHigh { get; set; }
    public int OpenMedium { get; set; }
    public int OpenLow { get; set; }
    public int OpenBySeverityTotal => OpenHigh + OpenMedium + OpenLow;
    public List<CategoryCount> OpenByDepartment { get; set; } = new();

    public List<string> HeatmapCategories { get; set; } = new();
    public List<HeatmapRow> Heatmap { get; set; } = new();

    public List<TopViolationRow> TopViolations { get; set; } = new();

    // The network rating word (RatingKey, 90/85/75 tiers) was removed 2026-10-01 — the view uses
    // Services/ScoreRating, the single scale shared with the audit report.
}

public static class QualityDashboardRanges
{
    public const string Today = "today";
    public const string Week = "week";
    public const string Month = "month";
    public const string Quarter = "quarter";

    public static readonly string[] All = { Today, Week, Month, Quarter };

    public static int Days(string range) => range switch
    {
        Today => 1,
        Week => 7,
        Quarter => 90,
        _ => 30
    };

    public static string Normalize(string? range) => All.Contains(range) ? range! : Month;
}

public class TrendPoint
{
    /// <summary>First day of the bucket (the day itself for daily points).</summary>
    public DateOnly Date { get; set; }
    public decimal? Score { get; set; }
}

public class RepeatedViolationInsight
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string QuestionText { get; set; } = string.Empty;
    public int Times { get; set; }
}

public class DueSoonDepartmentInsight
{
    public int DepartmentId { get; set; }
    public string DepartmentName { get; set; } = string.Empty;
    public int Count { get; set; }
}

public class ImprovedBranchInsight
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public decimal Delta { get; set; }

    /// <summary>Audit.Id, or VisitGroup.Id when <see cref="IsGroup"/> (2026-10-09, ScoredResults).</summary>
    public int AuditId { get; set; }
    public bool IsGroup { get; set; }
}

public class PendingApprovalRow
{
    public int TicketId { get; set; }
    public string Severity { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string? ResolvedByName { get; set; }
    public DateTime? ResolvedAt { get; set; }
}

public class TodayVisitRow
{
    public int VisitId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public int? AuditId { get; set; }
    public decimal? Score { get; set; }
}

public class QmBranchRow
{
    public BranchRow Row { get; set; } = new();

    /// <summary>Last ≤8 audit scores, oldest first.</summary>
    public List<decimal> Trend { get; set; } = new();
    public decimal? TrendDelta => Trend.Count >= 2 ? Trend[^1] - Trend[0] : null;
}

public class HeatmapRow
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;

    /// <summary>The branch's latest scored result: Audit.Id, or VisitGroup.Id when <see cref="IsGroup"/>
    /// (2026-10-09 — a group's cells are its scored parts' category scores).</summary>
    public int AuditId { get; set; }
    public bool IsGroup { get; set; }

    /// <summary>Category display name → score (0–100).</summary>
    public Dictionary<string, decimal> Cells { get; set; } = new();
}

public class TopViolationRow
{
    public int QuestionId { get; set; }
    public string Reference => BranchAudit.Domain.Entities.AuditQuestion.FormatReference(QuestionId);
    public string Text { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public int Count { get; set; }
    public int BranchCount { get; set; }
}
