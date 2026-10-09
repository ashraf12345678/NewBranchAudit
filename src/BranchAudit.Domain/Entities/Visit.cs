using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// The entry point of the audit process (2026-09-19, superseding the earlier same-day
/// "ScheduledVisit as a side-tracking table" design): a QualityManager (or other admin) assigns
/// a Supervisor a specific Branch and AuditTemplate ("survey") to visit on a specific date. A
/// Supervisor can no longer start an audit freely — SubmitAuditCommandHandler now requires a
/// VisitId and enforces that it belongs to the caller, is due today, and isn't already
/// completed. Renamed from ScheduledVisit once the audit-submission side of the app was renamed
/// out of the way (VisitsController → AuditsController) to free up the "Visit" name for this,
/// the more literal fit.
///
/// SupervisorBranch is not consulted when scheduling one: any active Supervisor can be assigned
/// any active Branch, using any active AuditTemplate, no restriction.
///
/// Supports recurrence (RecurrenceType): a recurring rule is materialized up front as real
/// individual rows (not stored as just a rule) — roughly the next 3 months of occurrences are
/// generated at creation time, all sharing RecurrenceGroupId. More occurrences are generated
/// automatically as existing ones run out — see SubmitAuditCommandHandler (immediate top-up when
/// the last generated occurrence in a group is completed) and
/// WebApi.Services.IVisitRecurrenceService (lazy top-up when a supervisor's or admin's visit list
/// is next viewed, covering the "date passed without being completed" case too, since this app
/// has no background job/scheduler to notice that on its own).
/// </summary>
public class Visit : BaseEntity
{
    /// <summary>Identity user id of the Supervisor this visit is assigned to.</summary>
    public string SupervisorId { get; set; } = string.Empty;

    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    /// <summary>The checklist ("survey") the supervisor must fill out for this visit — required
    /// and fixed; the supervisor has nothing to pick when they start the audit, since both the
    /// branch and the template are already decided by whoever created this Visit.</summary>
    public int TemplateId { get; set; }
    public AuditTemplate Template { get; set; } = null!;

    public DateOnly ScheduledDate { get; set; }

    /// <summary>Identity user id of whoever created this visit (the QualityManager/admin).</summary>
    public string CreatedByUserId { get; set; } = string.Empty;

    public RecurrenceType RecurrenceType { get; set; } = RecurrenceType.None;

    /// <summary>Computed, not a column — same convention as Ticket.IsOverdue (get-only property,
    /// no setter, so EF Core's convention-based discovery skips it, no explicit .Ignore()
    /// needed). Deliberately not stored: RecurrenceType alone already says whether this is
    /// recurring, so a separate IsRecurring column could only ever drift out of sync with it.</summary>
    public bool IsRecurring => RecurrenceType != RecurrenceType.None;

    /// <summary>
    /// Links every occurrence generated from the same recurring rule together — null for a
    /// one-time (RecurrenceType.None) visit. Set once at creation and copied onto every
    /// auto-generated top-up occurrence, so "what's the furthest-out generated date for this
    /// rule" can be found with a single GroupBy.
    /// </summary>
    public Guid? RecurrenceGroupId { get; set; }

    /// <summary>Set once the supervisor actually submits the audit for this visit
    /// (SubmitAuditCommandHandler sets this — via the Audit navigation property — and
    /// IsCompleted together, in the same SaveChangesAsync call). Null means the visit hasn't
    /// happened yet.</summary>
    public int? AuditId { get; set; }
    public Audit? Audit { get; set; }

    /// <summary>
    /// True once AuditId is set. Kept as its own stored flag (rather than only checking
    /// AuditId.HasValue) because that's literally what every query in this feature already
    /// filters on (e.g. "upcoming, not-yet-completed visits") — same reasoning as
    /// Ticket.Status vs. re-deriving state from other columns every time. Stays false forever if
    /// the date passes without a matching audit ("missed" — tracked implicitly by ScheduledDate
    /// being in the past with IsCompleted still false; there is no separate status enum for this).
    /// </summary>
    public bool IsCompleted { get; set; }

    /// <summary>
    /// 2026-10-01: soft cancel ("حذف" on the admin Visits page). A cancelled visit is never
    /// deleted — the row stays so the recurrence top-up (which only generates dates AFTER a
    /// group's max ScheduledDate) can never recreate that date. Every Visits query excludes it via
    /// VisitRules.NotCancelled(). A completed visit can never be cancelled (CancelVisitCommandHandler).
    /// </summary>
    public DateTime? CancelledAt { get; set; }
    public string? CancelledByUserId { get; set; }

    /// <summary>Computed, not a column (same convention as IsRecurring).</summary>
    public bool IsCancelled => CancelledAt.HasValue;

    /// <summary>
    /// 2026-10-01: set on EVERY row of a recurrence group when the admin cancels "this and all
    /// following" — the last date the series may have occurrences on. A group with an end date is
    /// stopped: neither VisitRecurrenceService nor SubmitAuditCommandHandler extends it again.
    /// Null = the series runs on (and always null for a one-time visit).
    /// </summary>
    public DateOnly? RecurrenceEndDate { get; set; }

    /// <summary>
    /// 2026-10-09: set when this visit is one part of a «زيارة مجمّعة» (one template + one supervisor of
    /// the group). Null for every single visit (all visits created before this date included). A part is
    /// never recurring itself — the group recurs as a unit (VisitGroup.RecurrenceType).
    /// </summary>
    public int? VisitGroupId { get; set; }
    public VisitGroup? VisitGroup { get; set; }
}
