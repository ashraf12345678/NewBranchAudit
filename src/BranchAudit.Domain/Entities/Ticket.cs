using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

public class Ticket : BaseEntity
{
    public int TicketTypeId { get; set; }
    public TicketType TicketType { get; set; } = null!;

    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    /// <summary>Set only when auto-generated from a negative audit answer.</summary>
    public int? SourceAuditAnswerId { get; set; }
    public AuditAnswer? SourceAuditAnswer { get; set; }

    /// <summary>False = auto-generated from an Audit answer, True = opened manually by the supervisor.</summary>
    public bool CreatedManually { get; set; }

    public string CreatedById { get; set; } = string.Empty; // Identity user Id

    public string? Description { get; set; }

    public SeverityLevel Severity { get; set; } = SeverityLevel.Low;

    public TicketStatus Status { get; set; } = TicketStatus.Open;

    /// <summary>Branch manager responsible for resolving this ticket.</summary>
    public string? AssignedToUserId { get; set; }

    public string? ResolutionNotes { get; set; }

    public DateTime? ClosedAt { get; set; }

    public string? ClosedById { get; set; }

    // Navigation
    public ICollection<TicketStatusLog> StatusLogs { get; set; } = new List<TicketStatusLog>();

    /// <summary>
    /// Evidence photos the Branch Manager attaches when closing the ticket (2026-09-15 close
    /// popup) — see TicketAttachment.
    /// </summary>
    public ICollection<TicketAttachment> Attachments { get; set; } = new List<TicketAttachment>();
}
