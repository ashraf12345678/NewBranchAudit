using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): «عرض سعر» on a work order. Amounts are in the maintenance currency
/// (MaintenanceSettings); VatAmount = PreTaxAmount × the VAT rate at the time it was added (0 for a
/// supplier that isn't VAT-registered), Total = PreTax + VAT. Rejected quotations are kept.
/// CreatedBy (BaseEntity) = the Maintenance Manager who added it.
/// </summary>
public class Quotation : BaseEntity
{
    public int WorkOrderId { get; set; }
    public WorkOrder WorkOrder { get; set; } = null!;

    public int SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;

    public string Description { get; set; } = string.Empty;

    public decimal PreTaxAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }

    /// <summary>Free text, e.g. «ضمان 6 شهور». Null = no warranty stated.</summary>
    public string? WarrantyText { get; set; }

    /// <summary>Optional scan of the quotation (image or PDF).</summary>
    public string? FileUrl { get; set; }

    public QuotationStatus Status { get; set; } = QuotationStatus.Collected;
    public DateTime? NominatedAt { get; set; }

    /// <summary>Reject reason (mandatory on reject).</summary>
    public string? DecisionReason { get; set; }
    public string? DecidedById { get; set; }
    public DateTime? DecidedAt { get; set; }
}
