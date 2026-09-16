using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// One entry in a Ticket's status history. Written once when the ticket is
/// created (Status = Open) and once more on every later status change
/// (currently only BranchManagerController.CloseTicket -> Closed), so the
/// "status log" shown on the ticket-details screen is a real audit trail,
/// not just Ticket's current Status/ClosedAt fields.
/// </summary>
public class TicketStatusLog : BaseEntity
{
    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;

    public TicketStatus Status { get; set; }

    /// <summary>Identity user id of whoever caused this entry. Null only for system-generated entries, if any.</summary>
    public string? ChangedById { get; set; }

    public DateTime ChangedAt { get; set; }

    public string? Notes { get; set; }
}
