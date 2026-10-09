namespace BranchAudit.Domain.Common;

/// <summary>
/// 2026-09-19 bug fix: centralizes "what's today's date, in the business's own local time."
/// Every "is this due today?" / "is this overdue?" check in this app used to compute today as
/// DateOnly.FromDateTime(DateTime.UtcNow) or DateTime.UtcNow.Date directly — but a
/// Visit.ScheduledDate / Ticket.DueDate is a plain calendar date the user picked with no
/// timezone attached, meant as "today" in THEIR wall-clock terms, not UTC's. Whenever the
/// business's timezone is ahead of UTC (assumed Egypt/Africa/Cairo here — there is no per-user
/// or per-branch timezone setting anywhere in this data model to read instead), local midnight
/// arrives before UTC midnight does. For that whole gap each day, UtcNow.Date is still
/// "yesterday" relative to the user's own calendar — so a Visit genuinely due today showed as
/// locked/unavailable ("لا يمكن بدء هذه الزيارة إلا في تاريخها المحدد") purely because the
/// server measured "today" in the wrong timezone. Reported live: at 2026-09-18 23:53 UTC, a
/// supervisor whose own "today" was already 2026-09-19 (per Africa/Cairo, UTC+2/+3) couldn't
/// start a visit scheduled for that date.
///
/// Fix: every one of those checks now reads AppClock.Today/AppClock.Now instead of computing
/// UTC's date directly. If this business actually operates in a different timezone, change
/// BusinessTimeZoneId below — one place, not a re-audit of every call site.
/// </summary>
public static class AppClock
{
    /// <summary>IANA id, resolved via ICU (works cross-platform in .NET 8, including on
    /// Windows) — falls back to the Windows-only id, then to UTC itself, so this never throws
    /// even on a machine/container with no timezone database at all.</summary>
    private const string BusinessTimeZoneId = "Africa/Cairo";
    private const string BusinessTimeZoneIdWindowsFallback = "Egypt Standard Time";

    private static readonly TimeZoneInfo BusinessTimeZone = ResolveTimeZone();

    private static TimeZoneInfo ResolveTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(BusinessTimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(BusinessTimeZoneIdWindowsFallback);
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }

    /// <summary>Now, in the business's local time — use for any "what time is it right now"
    /// question that should match the user's own wall clock.</summary>
    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, BusinessTimeZone);

    /// <summary>Today's date, in the business's local time — use instead of
    /// DateOnly.FromDateTime(DateTime.UtcNow) / DateTime.UtcNow.Date for any "is this due today"
    /// or "is this overdue" comparison against a plain calendar date the user picked.</summary>
    public static DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>2026-10-02: the business week starts on Saturday (Egypt's working week, Sat–Thu).</summary>
    public const DayOfWeek FirstDayOfWeek = DayOfWeek.Saturday;

    /// <summary>The first day (business-local) of the week that contains <see cref="Today"/>.</summary>
    public static DateOnly WeekStart
    {
        get
        {
            var today = Today;
            return today.AddDays(-(((int)today.DayOfWeek - (int)FirstDayOfWeek + 7) % 7));
        }
    }

    /// <summary>The UTC instant at which <paramref name="date"/> starts in the business timezone —
    /// for comparing a business-local date against UTC timestamps (CreatedAt, CompletedAt, …).</summary>
    public static DateTime StartOfDayUtc(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), BusinessTimeZone);

    /// <summary>2026-10-02: a stored UTC instant (SubmittedAt, …) shown as business-local wall-clock time.</summary>
    public static DateTime ToBusinessTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), BusinessTimeZone);
}
