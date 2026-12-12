namespace BranchAudit.Application.Sales;

/// <summary>2026-10-24: appsettings «Sales».</summary>
public class SalesOptions
{
    public const string SectionName = "Sales";

    /// <summary>
    /// قبل الساعة دي (بتوقيت الفرع) اليوم التجاري لسه هو اليوم اللي فات — عشان الشيفت الليلي اللي بيخلص بعد نص الليل
    /// يتسجل على يوم بدايته. 6 = لحد 5:59 الصبح.
    /// </summary>
    public int NightShiftCutoffHour { get; set; } = 6;
}

/// <summary>
/// 2026-10-24: Sales — THE business-day rule. Shifts are logged on the business day only (any other day → 403); the
/// night shift that ends after midnight still belongs to the day it started: before <see cref="SalesOptions.NightShiftCutoffHour"/>
/// (business-local time) the business day is yesterday.
/// </summary>
public static class SalesBusinessDay
{
    public static DateOnly For(DateTime businessLocalNow, int cutoffHour)
    {
        var today = DateOnly.FromDateTime(businessLocalNow);
        return businessLocalNow.Hour < Math.Clamp(cutoffHour, 0, 12) ? today.AddDays(-1) : today;
    }

    /// <summary>2026-11-28 (inventory): the business day a stored UTC instant belongs to — the same rule, applied to
    /// AppClock.ToBusinessTime(utc) (e.g. the day a branch order was submitted).</summary>
    public static DateOnly OfUtc(DateTime utc, int cutoffHour) =>
        For(BranchAudit.Domain.Common.AppClock.ToBusinessTime(utc), cutoffHour);

    /// <summary>2026-11-28 (inventory): a UTC window that surely contains every instant of business day
    /// <paramref name="day"/> (wide on purpose — callers filter exactly with <see cref="OfUtc"/>).</summary>
    public static (DateTime FromUtc, DateTime ToUtc) WideUtcWindow(DateOnly day) =>
        (BranchAudit.Domain.Common.AppClock.StartOfDayUtc(day), BranchAudit.Domain.Common.AppClock.StartOfDayUtc(day.AddDays(2)));
}
