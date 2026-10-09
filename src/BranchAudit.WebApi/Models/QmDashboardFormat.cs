using System.Globalization;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// Display helpers for the QualityManager dashboard view and its partials (2026-09-30 — moved out of
/// the view's @functions when the filtered parts became partials refreshed without a page reload).
/// Views use it via <c>@using static BranchAudit.WebApi.Models.QmDashboardFormat</c>.
/// </summary>
public static class QmDashboardFormat
{
    // Shared Tailwind class strings (site.css tokens, so both themes work).
    public const string Card = "bg-[rgb(var(--rgb-surface))] border border-[rgb(var(--rgb-border))] rounded-2xl shadow-sm";
    public const string Muted = "text-[rgb(var(--rgb-text-muted))]";
    public const string Faint = "text-[rgb(var(--rgb-text-faint))]";
    public const string Heading = "text-[rgb(var(--rgb-text-heading))]";
    public const string Chip = "text-[11px] font-bold px-2 py-0.5 rounded-md bg-[rgb(var(--rgb-surface-2))] border border-[rgb(var(--rgb-border))] text-[rgb(var(--rgb-text-secondary))]";
    public const string Link = "text-xs text-[rgb(var(--rgb-text-faint))] hover:text-[rgb(var(--rgb-accent-text))] no-underline inline-flex items-center gap-1 transition";

    public static CultureInfo DisplayCulture => CultureInfo.GetCultureInfo(UiLanguage.IsEnglish ? "en-US" : "ar-EG");
    public static string Arrow => UiLanguage.IsEnglish ? "arrow-right" : "arrow-left";

    public static string PeriodText(int days) => days == 1 ? UiText.T("اليوم") : UiText.T("آخر {0} يوم", days);

    // "+3" / "-2" / "0" — always rendered inside <span dir="ltr" class="inline-block">.
    public static string Signed(decimal value) => (value > 0 ? "+" : "") + value.ToString("0.#", CultureInfo.InvariantCulture);

    public static string SevVar(string severity) => severity switch
    {
        "High" => "--rgb-sev-high",
        "Medium" => "--rgb-sev-medium",
        _ => "--rgb-sev-low"
    };

    public static string SevLabel(string severity) => severity switch
    {
        "High" => UiText.T("عالية"),
        "Medium" => UiText.T("متوسطة"),
        _ => UiText.T("منخفضة")
    };

    // (ScoreVar — branch score bar colored relative to the target — was replaced 2026-10-01 by
    // ScoreRating.CssVar, so the branch table uses the same tiers as the rest of the app.)

    // Heatmap cell: diverging around the target (same formula as the mockup's color-mix).
    // Deliberately NOT ScoreRating tiers: it shades per-category scores by distance from the
    // configurable compliance target, a continuous scale rather than a rating.
    public static (string Background, bool DarkCell) Heat(decimal v, decimal target)
    {
        double t; string tone; double pct;
        if (v >= target)
        {
            t = Math.Min((double)(v - target) / 13.0, 1);
            tone = "--rgb-heat-good"; pct = 15 + t * 75;
        }
        else
        {
            t = Math.Min((double)(target - v) / 30.0, 1);
            tone = "--rgb-heat-bad"; pct = 15 + t * 80;
        }
        var bg = $"color-mix(in oklab, rgb(var(--rgb-surface-2)), rgb(var({tone})) {pct.ToString("0", CultureInfo.InvariantCulture)}%)";
        return (bg, t > .45);
    }

    public static string SparkPoints(List<decimal> values, int w = 74, int h = 22)
    {
        if (values.Count < 2) return string.Empty;
        var min = values.Min(); var max = values.Max();
        var span = max - min == 0 ? 1 : max - min;
        return string.Join(" ", values.Select((v, i) =>
            FormattableString.Invariant($"{(double)i * (w - 4) / (values.Count - 1) + 2:0.#},{h - 3 - (double)((v - min) / span) * (h - 6):0.#}")));
    }

    public static string RelativeDay(DateTime? date, DateOnly today)
    {
        if (!date.HasValue) return "—";
        var days = today.DayNumber - DateOnly.FromDateTime(date.Value).DayNumber;
        return days switch
        {
            <= 0 => UiText.T("اليوم"),
            1 => UiText.T("أمس"),
            < 30 => UiText.T("منذ {0} أيام", days),
            _ => date.Value.ToString("yyyy-MM-dd")
        };
    }
}
