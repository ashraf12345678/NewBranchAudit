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

    public string AverageScoreCssClass => AverageScore switch
    {
        null => "score-mid",
        >= 85 => "score-good",
        >= 60 => "score-mid",
        _ => "score-bad"
    };
}

public class AdminViewModel
{
    public int TotalBranches { get; set; }
    public int TotalTemplates { get; set; }
    public int TotalSupervisors { get; set; }

    /// <summary>Total AspNetUsers rows, any role — shown on the new "الموظفون" admin hub card (2026-09-15).</summary>
    public int TotalEmployees { get; set; }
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
    /// Email of the same BranchManager-role user, if any — shown on the "إجمالي الفروع" cards
    /// view (Dashboard/BranchesOverview, 2026-09-15) so the branch box is a self-contained
    /// contact card, not just a name.
    /// </summary>
    public string? BranchManagerEmail { get; set; }

    public decimal? LastScore { get; set; }

    /// <summary>Id of the branch's most recent submitted Audit, if any — links to VisitsController.Details.</summary>
    public int? LastAuditId { get; set; }

    /// <summary>VisitDate of the branch's most recent submitted Audit, if any.</summary>
    public DateTime? LastVisitDate { get; set; }

    public int OpenTicketsCount { get; set; }

    public string ScoreCssClass => LastScore switch
    {
        >= 85 => "score-good",
        >= 60 => "score-mid",
        _ => "score-bad"
    };
}

/// <summary>
/// The "إجمالي الفروع" stat box on the Home dashboard links here: every active branch as a card
/// (name, manager name + email, last score, open tickets), reusing the same BranchRow the Home
/// table already builds — just rendered as boxes instead of a table row (2026-09-15).
/// </summary>
public class BranchesOverviewViewModel
{
    public List<BranchRow> Branches { get; set; } = new();
}

/// <summary>
/// Branch Manager's own home dashboard (2026-09-15, "branch health dashboard" request) — see
/// DashboardController.BranchHome for how each field is computed.
/// </summary>
public class BranchHomeViewModel
{
    /// <summary>False when the signed-in BranchManager has no ManagedBranchId set yet (or it
    /// points at a branch that no longer exists) — the view shows a "no branch assigned" empty
    /// state instead of every KPI defaulting to zero, which would look like a healthy branch
    /// rather than a misconfigured account.</summary>
    public bool HasBranch { get; set; }

    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;

    /// <summary>Average TotalScore across the branch's most recent submitted audits (up to 10) —
    /// a smoothed "branch health" figure, distinct from LastAuditScore (just the latest one).
    /// Null if the branch has no submitted audits yet.</summary>
    public decimal? BranchHealthScore { get; set; }

    /// <summary>How many audits actually went into BranchHealthScore (1–10) — shown as a caption
    /// so "82%" doesn't get read as more statistically solid than it is on a branch with only
    /// one or two visits so far.</summary>
    public int AuditsConsideredForHealth { get; set; }

    public decimal? LastAuditScore { get; set; }
    public DateTime? LastAuditDate { get; set; }

    public int OpenTicketsCount { get; set; }
    public int HighSeverityOpenCount { get; set; }

    /// <summary>Up to 10 points, oldest first — the branch's audit scores over time. The view
    /// only draws a line chart when there are at least 2 points; a single audit isn't a trend.</summary>
    public List<PerformancePoint> PerformanceTrend { get; set; } = new();

    /// <summary>Currently-open tickets (not Closed/Rejected) grouped by TicketType, highest count
    /// first — feeds the "القضايا المفتوحة حسب الفئة" donut.</summary>
    public List<CategoryCount> CategoryBreakdown { get; set; } = new();

    /// <summary>The 5 most recently created tickets for this branch, any status.</summary>
    public List<TicketRow> RecentTickets { get; set; } = new();

    public string HealthCssClass => BranchHealthScore switch
    {
        null => "score-mid",
        >= 85 => "score-good",
        >= 60 => "score-mid",
        _ => "score-bad"
    };

    public string LastAuditCssClass => LastAuditScore switch
    {
        null => "score-mid",
        >= 85 => "score-good",
        >= 60 => "score-mid",
        _ => "score-bad"
    };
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
