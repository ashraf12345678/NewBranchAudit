using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

public class AuditQuestion : BaseEntity
{
    public int CategoryId { get; set; }
    public AuditCategory Category { get; set; } = null!;

    public string Text { get; set; } = string.Empty;

    public int Order { get; set; }

    /// <summary>
    /// Relative importance of this question. Used to calculate the weighted
    /// TotalScore of an Audit: (sum of weights of positive answers) / (sum of all weights) * 100
    /// </summary>
    public decimal Weight { get; set; } = 1;

    /// <summary>
    /// If true, a negative answer (IsChecked = false) automatically generates a Ticket.
    /// </summary>
    public bool IsTicketTrigger { get; set; }

    public int? DefaultTicketTypeId { get; set; }
    public TicketType? DefaultTicketType { get; set; }

    /// <summary>
    /// Starting severity suggested for the auto-generated ticket.
    /// May be overridden at runtime based on OccurrenceCount.
    /// </summary>
    public SeverityLevel? DefaultSeverity { get; set; }

    /// <summary>
    /// If true, the supervisor must attach a photo when answering "No" to this question.
    /// </summary>
    public bool RequiresPhotoOnNegative { get; set; }

    public bool IsActive { get; set; } = true;

    // Navigation
    public ICollection<AuditAnswer> Answers { get; set; } = new List<AuditAnswer>();
}
