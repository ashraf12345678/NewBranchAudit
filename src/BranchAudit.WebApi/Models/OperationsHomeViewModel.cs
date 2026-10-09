using BranchAudit.Domain.Entities;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// 2026-10-07: the Operations Manager's home («لوحة مدير التشغيل», Dashboard/Index for that role) — built by
/// Services/OperationsHomeService. Design: docs/design/operations-manager/home-mockup.html. Fixed layout: every section
/// always renders; no data → 0 / «—» / an empty-state line, never an invented number.
/// </summary>
public class OperationsHomeViewModel
{
    public string FirstName { get; set; } = string.Empty;
    public bool IsMorning { get; set; }
    public DateOnly Today { get; set; }
    public MaintenanceSettings Settings { get; set; } = new();

    // ---- Greeting ring: average audit score of the active branches this month ----
    /// <summary>Mean of each branch's average scored-audit score this business month; null = no audits.</summary>
    public decimal? RingScore { get; set; }
    public int AuditsThisMonth { get; set; }
    public int BranchesAuditedThisMonth { get; set; }

    // ---- Header numbers (IMaintenanceMetricsService) ----
    public int AwaitingQuotations { get; set; }
    public int AwaitingInvoices { get; set; }
    public int Awaiting => AwaitingQuotations + AwaitingInvoices;
    public decimal MonthSpend { get; set; }
    public decimal? MonthBudget { get; set; }
    public int? BudgetPercent => MonthBudget is > 0 ? (int)Math.Round(MonthSpend / MonthBudget.Value * 100) : null;
    public double? AverageDecisionHours { get; set; }
    public int DecisionsThisMonth { get; set; }

    // ---- «صندوق القرارات» ----
    public DecisionInboxModel Inbox { get; set; } = new();

    // ---- Side column ----
    public List<HomeTaskRow> MyTasks { get; set; } = new();
    public int MyTasksOpen { get; set; }
    public int MyTasksOverdue { get; set; }
    /// <summary>Tasks this user sent that are overdue (Services/SentTasksQuery, IsOverdue).</summary>
    public List<SentTaskRow> AssignedOverdue { get; set; } = new();
    public int AssignedOverdueTotal { get; set; }

    public decimal SpendPaid { get; set; }
    public decimal SpendApprovedUnpaid { get; set; }
    /// <summary>IMaintenanceMetricsService.MonthEndProjection — null in the first 3 days of the month.</summary>
    public decimal? MonthEndProjection { get; set; }
    public int UnpaidCount { get; set; }
    public decimal UnpaidTotal { get; set; }

    public List<OperationsAlert> Alerts { get; set; } = new();

    // ---- «الفروع تحت المتابعة» ----
    public List<OperationsBranchRow> Branches { get; set; } = new();
}

public class OperationsAlert
{
    public string Text { get; set; } = string.Empty;
    /// <summary>--rgb-* token.</summary>
    public string Tone { get; set; } = "--rgb-warning";
    public string Icon { get; set; } = "triangle-alert";
    /// <summary>Only set when the viewer may open that page (the server checks it again).</summary>
    public string? LinkText { get; set; }
    public string? LinkController { get; set; }
    public string? LinkAction { get; set; }
}

public class OperationsBranchRow
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? ManagerName { get; set; }
    public decimal? LastScore { get; set; }
    public int? LastAuditId { get; set; }

    /// <summary>2026-10-09: set instead of LastAuditId when the latest scored result is a «زيارة مجمّعة» (ScoredResults).</summary>
    public int? LastVisitGroupId { get; set; }
    public DateTime? LastVisitDate { get; set; }
    public int OpenTickets { get; set; }
    public int OverdueTickets { get; set; }
    public decimal MonthSpend { get; set; }
}
