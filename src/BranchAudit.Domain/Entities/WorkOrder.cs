using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): «أمر عمل» — 1:1 with a Ticket routed to a maintenance department
/// (Department.IsMaintenance). Created automatically at stage 1 when the ticket is routed; the ticket
/// number is the work order's display number. Every stage change goes through WebApi
/// Services/WorkOrderService (stage log + ticket status mapping). A ticket with a work order can't be
/// resolved through the old «حل التذكرة» flow.
/// CreatedAt/CreatedBy/UpdatedAt/UpdatedBy (BaseEntity) are the audit fields.
/// </summary>
public class WorkOrder : BaseEntity
{
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;

    public string Title { get; set; } = string.Empty;

    /// <summary>Required from the end of the assessment on.</summary>
    public int? CategoryId { get; set; }
    public MaintenanceCategory? Category { get; set; }

    /// <summary>Optional; must be an asset of the ticket's branch.</summary>
    public int? AssetId { get; set; }
    public Asset? Asset { get; set; }

    public WorkOrderPriority Priority { get; set; } = WorkOrderPriority.Normal;
    public WorkOrderStage Stage { get; set; } = WorkOrderStage.TicketReceived;

    /// <summary>
    /// 2026-10-07: created later for an already-existing ticket by «إنشاء أوامر العمل الناقصة»
    /// (WorkOrdersController.Backfill), not when the ticket was routed. Its SLA counts from that moment.
    /// </summary>
    public bool IsBackfilled { get; set; }

    /// <summary>«بانتظار قطع غيار» — a flag inside Execution, not a stage. Does not pause the SLA.</summary>
    public bool IsWaitingForParts { get; set; }

    /// <summary>Who does the work: the approved quotation's supplier, or the internal technician on a «بدون تكلفة» order.</summary>
    public int? ExecutorSupplierId { get; set; }
    public Supplier? ExecutorSupplier { get; set; }

    /// <summary>SLA snapshot: hours from MaintenanceSettings at creation (recomputed only on a priority change).</summary>
    public int SlaHours { get; set; }

    /// <summary>UTC. CreatedAt + SlaHours, calendar hours.</summary>
    public DateTime SlaDueAt { get; set; }

    public string? AssessmentNotes { get; set; }
    public string? AssessedById { get; set; }
    public DateTime? AssessedAt { get; set; }

    /// <summary>«بدون تكلفة»: internal technician, no quotation, no invoice (decided 2026-10-06).</summary>
    public bool NoCost { get; set; }
    public string? NoCostReason { get; set; }

    public DateTime? ExecutionStartedAt { get; set; }

    // ---- 2026-10-06: maintenance phase 2 (stages 6–8) ----

    /// <summary>«إنهاء التنفيذ» (5 → 6). Stops the SLA clock. Cleared when the work goes back to execution.</summary>
    public DateTime? ExecutionCompletedAt { get; set; }

    /// <summary>Last «إرسال للفرع» (6 → 7); the ticket becomes Resolved.</summary>
    public DateTime? SubmittedToBranchAt { get; set; }

    /// <summary>Stage 7 «تم الاستلام» by the branch's BranchManager.</summary>
    public DateTime? BranchConfirmedAt { get; set; }
    public string? BranchConfirmedById { get; set; }

    /// <summary>Last branch rejection (stage 7 → 5, ticket Reopened). Kept after a later confirmation as history.</summary>
    public DateTime? BranchRejectedAt { get; set; }
    public string? BranchRejectedById { get; set; }
    public string? BranchRejectionReason { get; set; }

    /// <summary>Stage 8 close (TicketsController.Approve) — QualityManager or OperationsManager, whoever acts first.</summary>
    public DateTime? ClosedAt { get; set; }
    public string? ClosedById { get; set; }
    public string? ClosedByRole { get; set; }

    public ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();

    public ICollection<WorkOrderStageLog> StageLogs { get; set; } = new List<WorkOrderStageLog>();
    public ICollection<Quotation> Quotations { get; set; } = new List<Quotation>();
}
