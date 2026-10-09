namespace BranchAudit.WebApi.Models;

// ---- Resource: Invoices (InvoicesController, read-only). New 2026-09-19 alongside
// Ticket.RequiredInvoice/Invoice — deliberately just a flat list for now, not a dashboard with
// real statistics (explicit request: don't over-engineer this until real data exists). ----

public class InvoicesViewModel
{
    public List<InvoiceRow> Invoices { get; set; } = new();

    /// <summary>Sum of every invoice's Amount — the one aggregate simple enough to show without
    /// it counting as "statistics we haven't designed yet".</summary>
    public decimal TotalAmount { get; set; }
}

public class InvoiceRow
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public string TicketTypeName { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string CreatedByName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
