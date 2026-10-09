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

    /// <summary>
    /// Branch manager responsible for resolving this ticket. Never actually set by any code path
    /// today — "who resolves this" is still derived at read time (the BranchManager-role user
    /// whose ManagedBranchId matches this ticket's branch) rather than stored here. Left as-is;
    /// AssignedToDepartmentId below is the real, code-driven assignment mechanism added 2026-09-16.
    /// </summary>
    public string? AssignedToUserId { get; set; }

    /// <summary>
    /// Department (team) this ticket is routed to, if any — added 2026-09-16 so a manually-
    /// created ticket can be handed to a team (e.g. "الصيانة") instead of only ever being
    /// implicitly worked by the branch's own manager. When set, only that department's manager
    /// (ApplicationUser.ManagedDepartmentId) may resolve this ticket — see
    /// TicketsController.Resolve. Null means "no department" — resolution stays with any
    /// BranchManager who has access to this ticket's branch, exactly as before this feature.
    /// </summary>
    public int? AssignedToDepartmentId { get; set; }
    public Department? AssignedToDepartment { get; set; }

    public string? ResolutionNotes { get; set; }

    public DateTime? ClosedAt { get; set; }

    public string? ClosedById { get; set; }

    /// <summary>
    /// Optional deadline for a manually-created ticket (2026-09-19) — set on
    /// TicketsController.Create, nothing sets it for auto-generated tickets today. Null means
    /// "no deadline", not "overdue" — see IsOverdue.
    /// </summary>
    public DateTime? DueDate { get; set; }

    /// <summary>
    /// Computed, not a column (no setter, so EF Core's convention-based discovery skips it —
    /// same reasoning as AuditAnswer.GeneratedTicketId being explicitly .Ignore()'d, just via a
    /// get-only property here instead since there's no real column to ignore). True only when
    /// there's a deadline, it's in the past, and the ticket isn't Closed — a Closed ticket that
    /// finished late doesn't need to keep flashing red forever.
    /// </summary>
    /// <summary>2026-09-19: compares against AppClock.Today (business-local date), not
    /// DateTime.UtcNow.Date — see AppClock's own doc comment for why.</summary>
    public bool IsOverdue => DueDate.HasValue && DateOnly.FromDateTime(DueDate.Value) < AppClock.Today && Status != TicketStatus.Closed;

    /// <summary>
    /// Whether resolving this ticket required an invoice — asked as a plain Yes/No question on
    /// the Resolve form (2026-09-19), not a separate audit-answer/question mechanism. When true,
    /// TicketsController.Resolve requires at least one Invoice (amount + image) before the
    /// resolve can be submitted, same enforcement pattern as resolutionNotes/evidenceImages.
    /// </summary>
    public bool RequiredInvoice { get; set; }

    /// <summary>Invoices submitted as proof of cost on Resolve, if any — see Invoice.cs. A ticket
    /// can have more than one (e.g. parts from different suppliers for the same fix).</summary>
    public ICollection<Invoice> Invoices { get; set; } = new List<Invoice>();

    // Navigation
    public ICollection<TicketStatusLog> StatusLogs { get; set; } = new List<TicketStatusLog>();

    /// <summary>
    /// Evidence photos the Branch Manager attaches when closing the ticket (2026-09-15 close
    /// popup) — see TicketAttachment.
    /// </summary>
    public ICollection<TicketAttachment> Attachments { get; set; } = new List<TicketAttachment>();
}
