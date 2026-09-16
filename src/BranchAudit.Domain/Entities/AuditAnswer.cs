using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

public class AuditAnswer : BaseEntity
{
    public int AuditId { get; set; }
    public Audit Audit { get; set; } = null!;

    public int QuestionId { get; set; }
    public AuditQuestion Question { get; set; } = null!;

    /// <summary>true = Yes/positive, false = No/negative.</summary>
    public bool IsChecked { get; set; }

    public string? Notes { get; set; }

    /// <summary>
    /// Auto-calculated at submission time for negative answers only:
    /// how many times this question has been answered negatively for this
    /// branch across all previous submitted audits (including this one).
    /// Null for positive answers.
    /// </summary>
    public int? OccurrenceCount { get; set; }

    /// <summary>Set if this negative answer auto-generated a ticket.</summary>
    public int? GeneratedTicketId { get; set; }
    public Ticket? GeneratedTicket { get; set; }

    // Navigation
    public ICollection<AuditAnswerAttachment> Attachments { get; set; } = new List<AuditAnswerAttachment>();
}
