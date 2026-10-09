using BranchAudit.Domain.Entities;

namespace BranchAudit.Application.Visits;

/// <summary>
/// 2026-10-01: Visit query rules needed by both Application (CancelVisitCommandHandler) and WebApi
/// (VisitQueries, the Visits page, dashboards, مهامي) — kept here so the rule exists once.
/// All of them translate to SQL.
/// </summary>
public static class VisitRules
{
    /// <summary>Excludes soft-cancelled visits. Apply to every Visits query that shows or counts
    /// visits. Deliberately NOT a global query filter: Audit → Visit navigations and the
    /// recurrence top-up's max-date lookup must still see cancelled rows.</summary>
    public static IQueryable<Visit> NotCancelled(this IQueryable<Visit> visits) =>
        visits.Where(v => v.CancelledAt == null);

    /// <summary>The occurrences "cancel this and all following" applies to: same recurrence group,
    /// on or after <paramref name="fromDate"/>, not completed, not already cancelled. Used by the
    /// cancel handler AND for the "(N زيارات)" count shown in the confirmation modal.</summary>
    public static IQueryable<Visit> CancellableFrom(this IQueryable<Visit> visits, Guid recurrenceGroupId, DateOnly fromDate) =>
        visits.Cancellable().Where(v => v.RecurrenceGroupId == recurrenceGroupId && v.ScheduledDate >= fromDate);

    /// <summary>Visits that may be cancelled at all: not completed (no audit) and not already cancelled.</summary>
    public static IQueryable<Visit> Cancellable(this IQueryable<Visit> visits) =>
        visits.Where(v => !v.IsCompleted && v.AuditId == null && v.CancelledAt == null);
}
