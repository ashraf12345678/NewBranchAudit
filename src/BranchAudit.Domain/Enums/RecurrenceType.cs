namespace BranchAudit.Domain.Enums;

/// <summary>
/// How a ScheduledVisit repeats. 2026-09-19 visits/scheduling rework — replaces the old
/// ScheduledVisitStatus (Scheduled/Done/Missed) model entirely; completion is now tracked via
/// ScheduledVisit.IsCompleted instead of a status enum.
/// </summary>
public enum RecurrenceType
{
    /// <summary>One-time visit — no further occurrences are generated.</summary>
    None = 0,
    Weekly = 1,
    Monthly = 2
}
