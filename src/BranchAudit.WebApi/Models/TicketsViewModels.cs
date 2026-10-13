using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Tickets (TicketsController) — replaces BranchManagerViewModels' ticket
// types and QualityManagerViewModels' ticket types, which were identical/near-identical
// duplicates split only by which role controller happened to declare them. ----

// 2026-10-13: the old TicketsViewModel (rows + severity/openOnly) was replaced by TicketsPageViewModel + TicketsFilter.

public class TicketRow
{
    public int Id { get; set; }
    public string TicketTypeName { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Optional deadline (2026-09-19), set only on manually-created tickets today —
    /// see TicketsController.Create. Null means no deadline was set.</summary>
    public DateTime? DueDate { get; set; }

    /// <summary>
    /// Same rule as Ticket.IsOverdue, just evaluated against this row's already-materialized
    /// DueDate/Status instead of inside the EF Core query (referencing the entity's computed
    /// property inside a .Select() projection isn't reliably translatable to SQL).
    /// </summary>
    /// <summary>2026-09-19: compares against AppClock.Today (business-local date), not
    /// DateTime.UtcNow.Date — see AppClock's own doc comment for why.</summary>
    public bool IsOverdue => DueDate.HasValue && DateOnly.FromDateTime(DueDate.Value) < AppClock.Today && Status != "Closed";

    /// <summary>
    /// Not rendered directly — used server-side to look up AssignedToName (and, on the Branch
    /// action, always the same branch so it's set once for the whole list).
    /// </summary>
    public int BranchId { get; set; }

    /// <summary>
    /// Always populated now (TicketsController.Index always includes Branch) — the view
    /// decides whether to render the column, since a BranchManager only ever has one branch.
    /// </summary>
    public string BranchName { get; set; } = string.Empty;

    /// <summary>
    /// Full name of the BranchManager-role user whose ManagedBranchId points at this ticket's
    /// branch — the ticket's Handler per the ticket-workflow assignment rules (2026-09-15: every
    /// ticket source currently assigns to the branch's Branch Manager). Null if the branch has
    /// no manager assigned yet. Ignored by the view when AssignedToDepartmentName is set (a
    /// department assignment takes display priority — see below).
    /// </summary>
    public string? AssignedToName { get; set; }

    /// <summary>
    /// Not rendered directly — used server-side to compute CanResolve (whether the current
    /// caller manages this department). 2026-09-16.
    /// </summary>
    public int? AssignedToDepartmentId { get; set; }

    /// <summary>Name of the department this ticket is routed to, if any (2026-09-16) — takes
    /// display priority over AssignedToName when set.</summary>
    public string? AssignedToDepartmentName { get; set; }

    /// <summary>
    /// Whether the current caller may resolve this specific ticket (2026-09-16) — computed
    /// server-side by TicketsController.CanResolveTicket, the same rule Resolve itself enforces.
    /// Drives whether the "حل التذكرة" button renders for this row.
    /// </summary>
    public bool CanResolve { get; set; }

    /// <summary>2026-10-10 (positions plan, phase 5): stage 7 and the branch is in the caller's ConfirmMaintenanceWork «فروعه».</summary>
    public bool CanConfirmMaintenance { get; set; }

    /// <summary>2026-10-06 (maintenance): the ticket's work order + its stage. Stages 7 and 8 both keep the
    /// ticket Resolved; lists use the stage to show «بانتظار تأكيد الفرع» vs «بانتظار الإغلاق».</summary>
    public int? WorkOrderId { get; set; }
    public BranchAudit.Domain.Enums.WorkOrderStage? WorkOrderStage { get; set; }

    // ---- 2026-10-13: the Tickets page redesign ----
    public string? BranchCity { get; set; }
    public DateTime? ClosedAt { get; set; }

    /// <summary>«اعتماد الإغلاق» / «رفض»: ValidateTickets + Resolved (+ stage 8 for a work-order ticket). Set by
    /// TicketListQuery.SetActions together with CanResolve / CanConfirmMaintenance — the one place the row rules live.</summary>
    public bool CanValidateClose { get; set; }

    /// <summary>«بانتظار قراري»: any of the three row actions.</summary>
    public bool CanAct => CanResolve || CanConfirmMaintenance || CanValidateClose;
}

/// <summary>2026-10-13: the «الوقت المتبقي (SLA)» cell — CreatedAt → DueDate in business dates; overdue = TicketRow.IsOverdue.</summary>
public enum TicketSlaKind { None, OnTrack, Soon, Overdue, ClosedOnTime, ClosedLate }

public readonly record struct TicketSla(TicketSlaKind Kind, int Days, int TotalDays, double Percent)
{
    /// <summary>≤ this many days left → orange.</summary>
    public const int SoonDays = 2;

    public static TicketSla Of(TicketRow t, DateOnly today)
    {
        if (!t.DueDate.HasValue)
            return new(TicketSlaKind.None, 0, 0, 0);
        var due = DateOnly.FromDateTime(t.DueDate.Value);
        var created = DateOnly.FromDateTime(AppClock.ToBusinessTime(t.CreatedAt));
        var total = Math.Max(1, due.DayNumber - created.DayNumber);
        if (t.Status == nameof(TicketStatus.Closed))
        {
            if (!t.ClosedAt.HasValue)
                return new(TicketSlaKind.None, 0, total, 0);
            var closed = DateOnly.FromDateTime(AppClock.ToBusinessTime(t.ClosedAt.Value));
            return closed <= due ? new(TicketSlaKind.ClosedOnTime, 0, total, 100) : new(TicketSlaKind.ClosedLate, closed.DayNumber - due.DayNumber, total, 100);
        }
        if (t.IsOverdue)
            return new(TicketSlaKind.Overdue, today.DayNumber - due.DayNumber, total, 100);
        var left = due.DayNumber - today.DayNumber;
        var percent = Math.Clamp((today.DayNumber - created.DayNumber) * 100.0 / total, 0, 100);
        return new(left <= SoonDays ? TicketSlaKind.Soon : TicketSlaKind.OnTrack, left, total, percent);
    }
}

public class TicketOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? City { get; set; }
}

/// <summary>2026-10-13: the dropdown contents of the filter bar — branches inside the caller's ViewTickets scope only.</summary>
public class TicketFilterOptions
{
    public List<string> Cities { get; set; } = new();
    public List<TicketOption> Branches { get; set; } = new();
    public List<TicketOption> Types { get; set; } = new();
    public List<TicketOption> Departments { get; set; } = new();

    /// <summary>False for a branch manager (one branch): no city / branch filters, no branch column, no «أكثر الفروع تذاكر».</summary>
    public bool ShowBranches { get; set; }
}

public class TicketFilterChip
{
    public string Label { get; set; } = string.Empty;
    public TicketsFilter Without { get; set; } = new();
}

/// <summary>2026-10-13: Views/Tickets/_TicketsResults.cshtml — tab counts, chips, table, pager.</summary>
public class TicketResultsModel
{
    public TicketsFilter Filter { get; set; } = new();
    public TicketFilterOptions Options { get; set; } = new();
    public List<TicketRow> Rows { get; set; } = new();
    public int Total { get; set; }
    public int PageCount { get; set; } = 1;

    /// <summary>Per status tab, respecting every other filter; key "" = «الكل».</summary>
    public Dictionary<string, int> TabCounts { get; set; } = new();
    public List<TicketFilterChip> Chips { get; set; } = new();
    public bool CanValidate { get; set; }
    public DateOnly Today { get; set; }
}

public class TicketStatusSlice
{
    public string Status { get; set; } = string.Empty;
    public int Count { get; set; }
}

public class TicketBranchBar
{
    public string Name { get; set; } = string.Empty;
    public int Open { get; set; }
    public int Closed { get; set; }
}

/// <summary>
/// 2026-10-13: Views/Tickets/_TicketsStats.cshtml — every number from Services/TicketStatsService (period + city + branch).
/// Null = cannot be computed honestly → the view shows «—» or leaves the sparkline / delta out.
/// </summary>
public class TicketStatsModel
{
    /// <summary>The filter the stats were built for (no-JS fallback links of the cards keep its period / city / branch).</summary>
    public TicketsFilter Filter { get; set; } = new();
    public string Range { get; set; } = ExecutiveRanges.Month;
    public int RangeDays { get; set; }
    public DateTime Now { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public int BranchCount { get; set; }
    public bool ShowBranches { get; set; }
    public bool CanValidate { get; set; }

    // hero
    public double? OnTimePercent { get; set; }
    public int OnTimeBase { get; set; }
    public int ClosedInPeriod { get; set; }
    public int AwaitingMe { get; set; }
    public decimal? AvgResolutionDays { get; set; }
    public decimal? AvgResolutionDaysPrevious { get; set; }

    // KPI cards
    public int OpenNow { get; set; }
    public int? OpenWeekDelta { get; set; }
    public List<int>? OpenSpark { get; set; }
    public int Overdue { get; set; }
    public int? OldestOverdueDays { get; set; }
    public int AwaitingClosure { get; set; }
    public int? OldestClosureDays { get; set; }
    public int HighOpen { get; set; }
    public int? HighOpenWeekDelta { get; set; }
    public List<int>? HighOpenSpark { get; set; }
    public int ReopenedNow { get; set; }
    public decimal? ReopenRate { get; set; }
    public List<int> ReopenSpark { get; set; } = new();

    // charts
    public const int Weeks = 12;
    public List<string> WeekLabels { get; set; } = new();
    public List<int> OpenedPerWeek { get; set; } = new();
    public List<int> ClosedPerWeek { get; set; } = new();
    public List<int> OverduePerWeek { get; set; } = new();
    public List<TicketStatusSlice> StatusSlices { get; set; } = new();
    public List<TicketBranchBar> TopBranches { get; set; } = new();

    /// <summary>Open tickets by age from AppClock.Today: 0–3, 4–7, 8–14, 15+ days.</summary>
    public int[] AgeBuckets { get; set; } = new int[4];
}

/// <summary>2026-10-13: the whole Tickets/Index page.</summary>
public class TicketsPageViewModel
{
    public TicketsFilter Filter { get; set; } = new();
    public TicketFilterOptions Options { get; set; } = new();
    public TicketResultsModel Results { get; set; } = new();
    public TicketStatsModel Stats { get; set; } = new();
    public bool CanCreate { get; set; }
    public bool CanResolveAny { get; set; }
    public bool CanValidate { get; set; }
}

public class BranchTicketsViewModel
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public List<TicketRow> Tickets { get; set; } = new();
}

public class TicketDetailsViewModel
{
    public int Id { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string TicketTypeName { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool CreatedManually { get; set; }
    public string CreatedByName { get; set; } = string.Empty;

    /// <summary>2026-10-07: the creator's role label («مدير جودة», «مدير التشغيل», «مدير فرع» …); null for an unknown user.</summary>
    public string? CreatedByRole { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Same derivation as TicketRow.AssignedToName — the ticket's branch manager, if any.</summary>
    public string? AssignedToName { get; set; }

    /// <summary>Email of the same assigned branch manager, if any.</summary>
    public string? AssignedToEmail { get; set; }

    /// <summary>Name of the department this ticket is routed to, if any (2026-09-16) — shown
    /// instead of AssignedToName/AssignedToEmail when set.</summary>
    public string? AssignedDepartmentName { get; set; }

    /// <summary>Whether the current caller may resolve this ticket — see TicketRow.CanResolve
    /// for the identical rule. 2026-09-16.</summary>
    public bool CanResolve { get; set; }

    /// <summary>2026-10-06 (maintenance phase 1): the ticket's work order, if it has one — the ticket
    /// is then worked through WorkOrders/Details and «حل التذكرة» is hidden and blocked.</summary>
    public int? WorkOrderId { get; set; }

    /// <summary>2026-10-06 (phase 2): the work order's stage (null without one).</summary>
    public BranchAudit.Domain.Enums.WorkOrderStage? WorkOrderStage { get; set; }

    /// <summary>2026-10-06 (phase 2): the caller is this branch's BranchManager and the work order waits at stage 7.</summary>
    public bool CanConfirmMaintenance { get; set; }

    public string? ResolutionNotes { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ClosedByName { get; set; }

    /// <summary>
    /// Photo URLs attached when the ticket was first reported (TicketsController.Create,
    /// 2026-09-19) — TicketAttachment.FileUrl where Purpose == Creation, relative to wwwroot.
    /// </summary>
    public List<string> CreationAttachments { get; set; } = new();

    /// <summary>
    /// Evidence photo URLs attached on Resolve (2026-09-15 popup) — TicketAttachment.FileUrl
    /// where Purpose == Resolution, relative to wwwroot.
    /// </summary>
    public List<string> ResolutionAttachments { get; set; } = new();

    public List<TicketStatusLogRow> StatusLogs { get; set; } = new();

    // ---- 2026-10-13: the Tickets page side panel (Tickets/Preview) ----
    public string? BranchCity { get; set; }
    public DateTime? DueDate { get; set; }

    /// <summary>The audit visit that generated the ticket (null = opened manually).</summary>
    public DateTime? SourceVisitDate { get; set; }
    public int? SourceAuditId { get; set; }

    /// <summary>ValidateTickets + Resolved (+ stage 8 for a work-order ticket) — same rule as the Details buttons.</summary>
    public bool CanValidateClose { get; set; }
}

public class TicketStatusLogRow
{
    public string Status { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; }
    public string? ChangedByName { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// Manual ticket creation form (2026-09-15, "إنشاء تذكرة جديدة" quick action) — BranchManager
/// files it against their own branch (server resolves the branch, no picker needed here).
/// </summary>
public class TicketCreateViewModel
{
    public List<TicketTypeOption> TicketTypes { get; set; } = new();

    /// <summary>Active departments to optionally route this ticket to (2026-09-16) — see
    /// DepartmentOption in DepartmentsViewModels.cs. Empty list means no departments exist yet,
    /// in which case the view just doesn't offer the picker.</summary>
    public List<DepartmentOption> Departments { get; set; } = new();

    /// <summary>
    /// 2026-10-07: QualityManager / OperationsManager create tickets for any active branch → a required
    /// «الفرع» picker (posted as <c>branchId</c>, re-validated server-side). False for the BranchManager,
    /// whose ticket always goes on its own branch (no picker, as before).
    /// </summary>
    public bool PicksBranch { get; set; }
    public List<TicketTypeOption> Branches { get; set; } = new();
    public int? SelectedBranchId { get; set; }

    /// <summary>
    /// 2026-10-08: the active type flagged TicketType.IsMaintenance and the active department flagged
    /// Department.IsMaintenance (null = none). Choosing that type pre-selects that department on the form
    /// (script only — the POST saves exactly what was posted).
    /// </summary>
    public int? MaintenanceTicketTypeId { get; set; }
    public int? MaintenanceDepartmentId { get; set; }

    /// <summary>2026-10-08: posted values kept on a validation-error re-render (Posted = true → the script never auto-fills).</summary>
    public bool Posted { get; set; }
    public int? SelectedTicketTypeId { get; set; }
    public int? SelectedDepartmentId { get; set; }

    public string? ErrorMessage { get; set; }
}

public class TicketTypeOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
