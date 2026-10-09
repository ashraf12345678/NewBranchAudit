using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-09: «زيارة مجمّعة» — one branch + one date with SEVERAL templates, each one a normal
/// Visit ("part") assigned to its own supervisor (Visit.VisitGroupId). A part is submitted exactly like
/// a single visit (SubmitAuditCommandHandler, unchanged rules); once every part is in — or a
/// QualityManager closes it with the completed parts — ONE combined result is stored here
/// (GroupVisitScoring, pooled question weights). Dashboards count that result once and never the parts'
/// own audits (ScoredResults).
///
/// Recurrence mirrors Visit: every occurrence is its own VisitGroup row (with its own parts), all
/// sharing RecurrenceGroupId; the parts themselves are never "recurring" (Visit.RecurrenceType = None,
/// RecurrenceGroupId = null), so the single-visit top-up never touches them.
/// </summary>
public class VisitGroup : BaseEntity
{
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    /// <summary>The occurrence's date. A part rescheduled by «تأجيل الجزء الناقص» gets its own later
    /// Visit.ScheduledDate; this one never moves (recurrence is computed from it).</summary>
    public DateOnly ScheduledDate { get; set; }

    public string CreatedByUserId { get; set; } = string.Empty;

    public RecurrenceType RecurrenceType { get; set; } = RecurrenceType.None;
    public Guid? RecurrenceGroupId { get; set; }

    /// <summary>Same meaning as Visit.RecurrenceEndDate: set on every occurrence by "cancel this and all
    /// following"; a series with an end date is never extended again.</summary>
    public DateOnly? RecurrenceEndDate { get; set; }

    public VisitGroupStatus Status { get; set; } = VisitGroupStatus.InProgress;

    /// <summary>Combined score (0–100), stored once when the group is closed; null while InProgress, and
    /// also null for a closed group when every included part's template has IncludeInScoring = false.</summary>
    public decimal? CombinedScore { get; set; }

    /// <summary>True when closed by a QualityManager with parts missing («نتيجة جزئية»).</summary>
    public bool IsPartial { get; set; }

    /// <summary>The latest Audit.VisitDate among the parts in the result — what dashboards use as this
    /// result's "visit date" (Audit.VisitDate for a single visit).</summary>
    public DateTime? ResultVisitDate { get; set; }

    /// <summary>When the result was stored (last part submitted, or the QM's partial close).</summary>
    public DateTime? ClosedAt { get; set; }

    /// <summary>The QualityManager who closed it as partial; null when it completed by itself.</summary>
    public string? ClosedByUserId { get; set; }

    /// <summary>Last «تأجيل الجزء الناقص» — who/when (the part's own UpdatedAt/UpdatedBy say which).</summary>
    public DateTime? RescheduledAt { get; set; }
    public string? RescheduledByUserId { get; set; }

    public DateTime? CancelledAt { get; set; }
    public string? CancelledByUserId { get; set; }

    public bool IsCancelled => CancelledAt.HasValue;
    public bool IsRecurring => RecurrenceType != RecurrenceType.None;
    public bool IsClosed => Status != VisitGroupStatus.InProgress;

    /// <summary>The parts (one Visit per template row), including cancelled ones.</summary>
    public ICollection<Visit> Parts { get; set; } = new List<Visit>();
}
