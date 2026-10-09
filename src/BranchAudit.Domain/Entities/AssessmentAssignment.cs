using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02: one exam assigned to one USER (not a branch — so other roles can take exams later
/// without a model change). Recurring assignments share RecurrenceGroupId; the next one is created
/// lazily when this one is completed or its due date passes. Cancelling is soft (CancelledAt).
/// </summary>
public class AssessmentAssignment : BaseEntity
{
    public int AssessmentId { get; set; }
    public Assessment Assessment { get; set; } = null!;

    public string AssignedToUserId { get; set; } = string.Empty;

    /// <summary>The user's ManagedBranchId at assignment time (reporting only; the user may move later).</summary>
    public int? BranchIdSnapshot { get; set; }
    public Branch? BranchSnapshot { get; set; }

    public string AssignedByUserId { get; set; } = string.Empty;

    // ---- timing ----
    public DateOnly DueDate { get; set; }

    /// <summary>
    /// First business date the exam can be started: the assignment date for a new assignment; for an
    /// automatically created recurring follow-up, the day after the previous due date — so next
    /// period's exam can't be taken right after this one («هيتفتح تلقائيًا {date}»).
    /// Not in the original spec's field list — added because a lazily created follow-up needs it.
    /// </summary>
    public DateOnly AvailableFrom { get; set; }

    public AssessmentRecurrence Recurrence { get; set; } = AssessmentRecurrence.None;
    public Guid? RecurrenceGroupId { get; set; }

    // ---- reminders ----
    public bool ReminderEnabled { get; set; }

    /// <summary>Set once a reminder was sent (automatic ≤ 2 days before due, or the QM's «تذكير»).</summary>
    public DateTime? ReminderSentAt { get; set; }

    // ---- cancellation (soft) ----
    public DateTime? CancelledAt { get; set; }
    public string? CancelledByUserId { get; set; }

    /// <summary>Computed, not a column.</summary>
    public bool IsCancelled => CancelledAt.HasValue;

    public ICollection<AssessmentAttempt> Attempts { get; set; } = new List<AssessmentAttempt>();
}
