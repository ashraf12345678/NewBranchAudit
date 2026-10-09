using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// "منذ 5 دقيقة"-style relative time for UTC timestamps (2026-09-26) — shared by the notification
/// bell and task comments. Relative time needs no timezone conversion (both sides are UTC); older
/// than 30 days falls back to the date.
/// </summary>
public static class TimeAgoText
{
    public static string From(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return UiText.T("الآن");
        if (span.TotalMinutes < 60) return UiText.T("منذ {0} دقيقة", (int)span.TotalMinutes);
        if (span.TotalHours < 24) return UiText.T("منذ {0} ساعة", (int)span.TotalHours);
        if (span.TotalDays < 30) return UiText.T("منذ {0} يوم", (int)span.TotalDays);
        return utc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }
}
