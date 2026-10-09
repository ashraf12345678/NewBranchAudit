using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Common.Services;

/// <summary>
/// Pure date-math for generating recurring ScheduledVisit occurrences — no DB access, so this is
/// shared as-is by SubmitAuditCommandHandler (Application layer, completion-triggered top-up)
/// and WebApi's IScheduledVisitService (lazy top-up on read) without either depending on the
/// other. Used both for the initial ~3-month batch generated at creation and for later top-ups.
/// </summary>
public static class VisitRecurrenceGenerator
{
    /// <summary>
    /// Occurrence dates strictly after <paramref name="afterDate"/>, up to and including
    /// <paramref name="until"/>, stepping weekly or monthly. Returns an empty list for
    /// RecurrenceType.None — a one-time visit has no further occurrences.
    /// </summary>
    public static List<DateOnly> GenerateOccurrences(DateOnly afterDate, DateOnly until, RecurrenceType type)
    {
        var dates = new List<DateOnly>();
        if (type == RecurrenceType.None)
            return dates;

        var current = type == RecurrenceType.Weekly ? afterDate.AddDays(7) : afterDate.AddMonths(1);
        while (current <= until)
        {
            dates.Add(current);
            current = type == RecurrenceType.Weekly ? current.AddDays(7) : current.AddMonths(1);
        }

        return dates;
    }
}
