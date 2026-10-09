namespace BranchAudit.Domain.Enums;

// 2026-10-06: Maintenance module («الصيانة»), phase 1 — see MemoryClaude/maintenance-module-plan.md.
// All stored as strings; the zero value is the default (rule 5) and new values are only ever appended.

/// <summary>
/// The 8 stages of a work order (plan 2.1) + the terminal Closed. Display number = (int)stage + 1.
/// Stages 6–8 exist from day one so the timeline can show them, but phase 1 never moves a work order
/// past Execution.
/// </summary>
public enum WorkOrderStage
{
    TicketReceived = 0,     // 1 تذكرة من الفرع — created automatically on routing
    Assessment = 1,         // 2 تقييم الصيانة
    Quotation = 2,          // 3 عرض السعر (collect + nominate)
    QuoteApproval = 3,      // 4 اعتماد السعر (OperationsManager)
    Execution = 4,          // 5 التنفيذ (+ waiting-for-parts flag)
    Completion = 5,         // 6 صور «بعد» + الفاتورة — phase 2
    BranchConfirmation = 6, // 7 تأكيد مدير الفرع — phase 2
    Closure = 7,            // 8 إغلاق — phase 2
    Closed = 8
}

/// <summary>Work-order priority. Normal is the zero/default value; lists sort Urgent → High → Normal → Low.</summary>
public enum WorkOrderPriority
{
    Normal = 0,
    Low = 1,
    High = 2,
    Urgent = 3
}

/// <summary>Who carries the work out: an outside vendor or the company's own technician.</summary>
public enum SupplierKind
{
    External = 0,
    Internal = 1
}

/// <summary>Asset condition — set by hand by the Maintenance Manager, not computed.</summary>
public enum AssetStatus
{
    Good = 0,
    NeedsFollowUp = 1,
    Critical = 2,
    Retired = 3
}

/// <summary>
/// Quotation life cycle (plan 1.3). The Maintenance Manager collects quotations and nominates one;
/// the Operations Manager approves it (the others become NotSelected) or rejects it with a reason.
/// At most one Nominated/Approved quotation per work order (filtered unique index + server check).
/// </summary>
public enum QuotationStatus
{
    Collected = 0,
    Nominated = 1,
    Approved = 2,
    Rejected = 3,
    NotSelected = 4
}

/// <summary>
/// 2026-10-06 (maintenance phase 2): invoice status. <b>Approved is the zero/default value on purpose</b>:
/// every invoice that existed before phase 2 (and every invoice the old «حل التذكرة» form still creates on
/// non-maintenance tickets) is Approved without any code change, stays out of the approval queue and can still
/// be marked Paid (decided 2026-10-06). Maintenance invoices are always written as PendingApproval explicitly.
/// </summary>
public enum InvoiceStatus
{
    Approved = 0,
    PendingApproval = 1,
    Rejected = 2,
    Paid = 3
}

/// <summary>What a MaintenanceApprovalLog row is about. Invoice is used from phase 2.</summary>
public enum MaintenanceApprovalEntity
{
    Quotation = 0,
    Invoice = 1
}

/// <summary>The step a MaintenanceApprovalLog row records. Submitted/Resubmitted/Paid are phase 2 (invoices).</summary>
public enum MaintenanceApprovalAction
{
    Nominated = 0,
    Approved = 1,
    Rejected = 2,
    Submitted = 3,
    Resubmitted = 4,
    Paid = 5
}
