using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Tickets (TicketsController) — replaces BranchManagerViewModels' ticket
// types and QualityManagerViewModels' ticket types, which were identical/near-identical
// duplicates split only by which role controller happened to declare them. ----

public class TicketsViewModel
{
    public List<TicketRow> Tickets { get; set; } = new();

    /// <summary>
    /// Set when Index was reached with a ?severity= filter (2026-09-16, dashboard stat-box
    /// deep links) — null means "all severities". Used by the view to show which filter is
    /// active and offer a way to clear it.
    /// </summary>
    public SeverityLevel? FilterSeverity { get; set; }

    /// <summary>Set when Index was reached with ?openOnly=true (same 2026-09-16 change).</summary>
    public bool FilterOpenOnly { get; set; }
}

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
