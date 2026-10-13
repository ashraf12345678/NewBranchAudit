using BranchAudit.Domain.Entities;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// 2026-10-13: «لوحة المدير التنفيذي» — Dashboard/Index for a user who holds ViewExecutiveDashboard but neither the
/// quality nor the operations dashboard (the CEO today). Built by Services/ExecutiveHomeService; design
/// docs/design/ceo-dashboard. Read-only: nothing here posts anywhere. Every number has a single source, listed on
/// the service; a value with no data stays null and renders as «—» (never invented).
/// </summary>
public class ExecutiveHomeViewModel
{
    public string FirstName { get; set; } = string.Empty;
    public bool IsMorning { get; set; }
    public DateOnly Today { get; set; }
    /// <summary>Business-local render time («آخر تحديث»).</summary>
    public DateTime Now { get; set; }

    public string Range { get; set; } = ExecutiveRanges.Month;
    public int RangeDays { get; set; }
    /// <summary>Selected city, or null = all. Branches without a City only show under «كل المدن».</summary>
    public string? City { get; set; }
    public string Tab { get; set; } = ExecutiveTabs.Summary;
    public List<string> Cities { get; set; } = new();

    /// <summary>CompanyOptions.ResolveNameAsync; null → the subtitle starts with «شبكة الفروع».</summary>
    public string? CompanyName { get; set; }
    public int BranchCount { get; set; }
    /// <summary>Distinct cities of the shown branches («غير محدد» counts as one).</summary>
    public int CityCount { get; set; }

    // ---- «المؤشر العام» (NetworkScoreSnapshots) ----
    public decimal? OverallScore { get; set; }
    /// <summary>The same snapshot at the start of the period.</summary>
    public decimal? OverallAtPeriodStart { get; set; }
    public decimal? OverallDelta => OverallScore is { } now && OverallAtPeriodStart is { } then ? now - then : null;
    public int BranchesInIndex { get; set; }
    public int CountGreen { get; set; }
    public int CountAmber { get; set; }
    public int CountRed { get; set; }

    // ---- KPI cards ----
    public int VisitsPlanned { get; set; }
    public int VisitsCompleted { get; set; }
    /// <summary>Completed visits per week, oldest first (last <see cref="ExecutiveHomeViewModel.SparkWeeks"/> weeks).</summary>
    public List<int> VisitsSpark { get; set; } = new();
    public int OpenTickets { get; set; }
    public int OverdueTickets { get; set; }
    public decimal? AvgResolutionDays { get; set; }
    public decimal? AvgResolutionDaysPrevious { get; set; }
    /// <summary>Weekly average resolution days, oldest first; null = nothing resolved that week.</summary>
    public List<decimal?> ResolutionSpark { get; set; } = new();

    // ---- maintenance (IMaintenanceMetricsService only) ----
    /// <summary>The viewer holds ViewMaintenance; otherwise every maintenance number shows «—».</summary>
    public bool CanViewMaintenance { get; set; }
    public MaintenanceSettings? MaintenanceSettings { get; set; }
    public decimal MonthSpend { get; set; }
    public decimal? MonthBudget { get; set; }
    public int? BudgetPercent => MonthBudget is > 0 ? (int)Math.Round(MonthSpend / MonthBudget.Value * 100) : null;
    public int WorkOrdersRunning { get; set; }
    public int SlaOnTime { get; set; }
    public int SlaTotal { get; set; }
    public int? SlaPercent => SlaTotal > 0 ? (int)Math.Round(SlaOnTime * 100m / SlaTotal) : null;

    // ---- summary tab ----
    /// <summary>12 weekly snapshots, oldest first; the last one = now.</summary>
    public List<decimal?> Trend { get; set; } = new();
    public decimal Target { get; set; }
    public List<AttentionItem> Attention { get; set; } = new();
    public List<BranchRow> Best { get; set; } = new();
    public List<BranchRow> Worst { get; set; } = new();
    public List<CityPerformance> CityPerformance { get; set; } = new();

    // ---- map tab ----
    public List<CityGroup> Map { get; set; } = new();
    public List<TopViolationRow> TopViolations { get; set; } = new();

    public const int TrendWeeks = 12;
    public const int SparkWeeks = 8;
    public const int RankSize = 5;
    /// <summary>A map tile gets the «N تذاكر» chip from this many open tickets.</summary>
    public const int TicketChipFrom = 3;
    /// <summary>«يحتاج انتباهك» rule (a): a drop of at least this many points vs the previous scored result.</summary>
    public const decimal DropPoints = 5;
    public const int MaxAttention = 3;
}

public static class ExecutiveRanges
{
    public const string Week = "week";
    public const string Month = "month";
    public const string Quarter = "quarter";
    public const string Year = "year";

    public static readonly string[] All = { Week, Month, Quarter, Year };

    public static int Days(string range) => range switch
    {
        Week => 7,
        Quarter => 90,
        Year => 365,
        _ => 30
    };

    public static string Normalize(string? range) => All.Contains(range) ? range! : Month;
}

public static class ExecutiveTabs
{
    public const string Summary = "summary";
    public const string Map = "map";

    public static string Normalize(string? tab) => tab == Map ? Map : Summary;
}

public enum AttentionTone { Danger, Warning }

/// <summary>One «يحتاج انتباهك» sentence. Responsible = the position(s) holding the matching permission; null = hidden.</summary>
public class AttentionItem
{
    public AttentionTone Tone { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string? Responsible { get; set; }
    /// <summary>Dashboard/Branch/{id} when the item is about one branch.</summary>
    public int? BranchId { get; set; }
}

public class CityPerformance
{
    public string Name { get; set; } = string.Empty;
    public decimal? Average { get; set; }
    public int Branches { get; set; }
}

public class CityGroup
{
    public string Name { get; set; } = string.Empty;
    public decimal? Average { get; set; }
    /// <summary>Worst scored first, then branches with no scored result.</summary>
    public List<BranchRow> Branches { get; set; } = new();
}
