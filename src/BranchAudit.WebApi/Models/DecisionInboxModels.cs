using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-10-07: «صندوق القرارات» (Views/Shared/_DecisionInbox.cshtml, built by Services/DecisionInboxService) — the
// Operations Manager home and the QualityManager home. Lists only; every button posts to the EXISTING action
// (MaintenanceApprovals/Approve·Reject·ApproveInvoice·RejectInvoice·MarkPaid, Tickets/Approve·Reopen), which re-checks
// policies, scope, state and the double-action guard. Design: docs/design/operations-manager/home-mockup.html.

public static class DecisionTabs
{
    public const string Quotations = "quotes";
    public const string Invoices = "invoices";
    public const string Close = "close";
    public const string Pay = "pay";
}

public class DecisionInboxModel
{
    /// <summary>ApproveMaintenanceSpend — the «عروض أسعار» + «فواتير» tabs.</summary>
    public bool CanApprove { get; set; }
    /// <summary>ValidateTickets — the «إغلاق» tab.</summary>
    public bool CanClose { get; set; }
    /// <summary>ManageMaintenanceFinance (Operations Manager only) — the «دفع» tab.</summary>
    public bool CanMarkPaid { get; set; }

    public List<DecisionQuotationGroup> Quotations { get; set; } = new();
    public List<DecisionInvoiceItem> Invoices { get; set; } = new();
    public List<DecisionClosingItem> Closing { get; set; } = new();
    public List<DecisionPaymentItem> Payments { get; set; } = new();

    /// <summary>Full counts (each list is capped at DecisionInboxService.TabSize).</summary>
    public int QuotationsTotal { get; set; }
    public int InvoicesTotal { get; set; }
    public int ClosingTotal { get; set; }
    public int ClosingMaintenanceTotal { get; set; }
    public int PaymentsTotal { get; set; }
    public decimal PaymentsAmount { get; set; }

    /// <summary>Oldest waiting quotation/invoice (UTC) — the header's «الأقدم من …»; computed before capping.</summary>
    public DateTime? OldestApprovalSince { get; set; }

    public string ActiveTab { get; set; } = DecisionTabs.Quotations;
    /// <summary>The page the forms return to (path + ?dtab=…), so the same tab is open after an action.</summary>
    public string PagePath { get; set; } = "/";
    public MaintenanceSettings Settings { get; set; } = new();

    public int Total => (CanApprove ? QuotationsTotal + InvoicesTotal : 0) + (CanClose ? ClosingTotal : 0) + (CanMarkPaid ? PaymentsTotal : 0);

    public string ReturnUrl(string tab) => PagePath + "?dtab=" + tab + "#decisions";
}

/// <summary>Sort/highlight fields shared by every decision row.</summary>
public abstract class DecisionItemBase
{
    /// <summary>When it started waiting for this decision (UTC).</summary>
    public DateTime WaitingSince { get; set; }
    public WorkOrderPriority Priority { get; set; } = WorkOrderPriority.Normal;
    public double WaitingHours => Math.Max((DateTime.UtcNow - WaitingSince).TotalHours, 0);
    /// <summary>Highlighted after <see cref="DecisionInboxService.LateHours"/> hours.</summary>
    public virtual bool IsLate => WaitingHours > DecisionInboxService.LateHours;
}

public class DecisionQuotationGroup : DecisionItemBase
{
    public int WorkOrderId { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string? CategoryName { get; set; }
    public int NominatedQuotationId { get; set; }
    public string NominatedSupplierName { get; set; } = string.Empty;
    public List<DecisionQuote> Quotes { get; set; } = new();
}

public class DecisionQuote
{
    public int Id { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public SupplierKind SupplierKind { get; set; }
    public decimal PreTaxAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public string? WarrantyText { get; set; }
    public string? FileUrl { get; set; }
    public bool IsNominated { get; set; }
    public bool IsCheapest { get; set; }
    /// <summary>IMaintenanceMetricsService.SupplierPerformanceAsync over the last 12 months; null = no completed jobs.</summary>
    public int? SlaPercent { get; set; }
    public int PastJobs { get; set; }
}

public class DecisionInvoiceItem : DecisionItemBase
{
    public int InvoiceId { get; set; }
    public int WorkOrderId { get; set; }
    public int TicketId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string? SupplierName { get; set; }
    public string? InvoiceNumber { get; set; }
    public decimal? QuotationTotal { get; set; }
    public decimal Amount { get; set; }
    public decimal? VariancePercent { get; set; }
    public string? VarianceReason { get; set; }
    public string FileUrl { get; set; } = string.Empty;
    public bool IsResubmission { get; set; }
    /// <summary>Before + after photos on the ticket (shown on the work order).</summary>
    public int PhotoCount { get; set; }
}

public class DecisionClosingItem : DecisionItemBase
{
    public int TicketId { get; set; }
    /// <summary>Set for a maintenance ticket (work order at stage 8).</summary>
    public int? WorkOrderId { get; set; }
    public bool IsMaintenance => WorkOrderId.HasValue;
    public string Title { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    /// <summary>After photos (maintenance) / resolution photos (regular), at most 4.</summary>
    public List<string> Photos { get; set; } = new();
    public int PhotoCount { get; set; }
    public string? ConfirmedByName { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public string? ResolvedByName { get; set; }
    public string? ResolutionNotes { get; set; }
    /// <summary>WorkOrderService.InvoicesAllowClosing; always true for a regular ticket.</summary>
    public bool CanCloseNow { get; set; } = true;
}

public class DecisionPaymentItem : DecisionItemBase
{
    public int InvoiceId { get; set; }
    public int WorkOrderId { get; set; }
    public int TicketId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? SupplierName { get; set; }
    public string? InvoiceNumber { get; set; }
    public decimal Amount { get; set; }
    public MaintenanceDecision? ApprovedBy { get; set; }
    /// <summary>Payments are not a same-day decision: highlighted after <see cref="DecisionInboxService.PaymentLateDays"/> days.</summary>
    public override bool IsLate => WaitingHours > DecisionInboxService.PaymentLateDays * 24;
}
