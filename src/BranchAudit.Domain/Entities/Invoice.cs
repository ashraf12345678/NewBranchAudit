using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// An invoice submitted as proof of cost when a ticket that required one is resolved
/// (2026-09-19) — see Ticket.RequiredInvoice and TicketsController.Resolve. A ticket can have
/// zero, one, or several invoices (e.g. parts from more than one supplier for the same fix).
///
/// 2026-10-06 (maintenance phase 2): the same table now also holds maintenance invoices — rows with a
/// WorkOrderId, uploaded by the Maintenance Manager at stage 6 against the work order's approved quotation,
/// approved/rejected and marked paid by the Operations Manager. Rows with no WorkOrderId are the old
/// resolve-form invoices: Status = Approved (the zero value; also set by the migration's data step), never
/// in the approval queue, still markable as Paid. Amount is always the total (pre-tax + VAT).
/// </summary>
public class Invoice
{
    public int Id { get; set; }

    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;

    /// <summary>Total amount (for maintenance invoices = PreTaxAmount + VatAmount).</summary>
    public decimal Amount { get; set; }

    /// <summary>The invoice file: an image (old resolve form) or an image/PDF (maintenance).</summary>
    public string ImageUrl { get; set; } = string.Empty;

    /// <summary>Identity user id of whoever submitted this invoice (the Handler resolving the ticket).</summary>
    public string CreatedById { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // ---- 2026-10-06: maintenance phase 2 ----

    /// <summary>Null = an old resolve-form invoice.</summary>
    public int? WorkOrderId { get; set; }
    public WorkOrder? WorkOrder { get; set; }

    /// <summary>The work order's approved quotation this invoice is checked against.</summary>
    public int? QuotationId { get; set; }
    public Quotation? Quotation { get; set; }

    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    /// <summary>Unique per supplier (filtered unique index + a friendly server check).</summary>
    public string? InvoiceNumber { get; set; }

    public decimal? PreTaxAmount { get; set; }
    public decimal? VatAmount { get; set; }

    /// <summary>
    /// Snapshot at submit time: (all non-rejected invoices on the work order incl. this one − the approved
    /// quotation total) ÷ that total × 100. Above 10 → VarianceReason is mandatory.
    /// </summary>
    public decimal? VariancePercent { get; set; }
    public string? VarianceReason { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Approved;
    public string? RejectionReason { get; set; }

    public string? ApprovedById { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public string? PaidById { get; set; }
    public DateTime? PaidAt { get; set; }

    /// <summary>Last change (resubmission, decision, payment).</summary>
    public DateTime? UpdatedAt { get; set; }
}
