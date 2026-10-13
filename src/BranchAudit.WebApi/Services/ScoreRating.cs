using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

public enum ScoreTier
{
    Excellent,
    VeryGood,
    Good,
    HighRisk
}

/// <summary>
/// 2026-10-01: the single rating scale for an audit/visit/branch score (0–100). Every place that
/// labels or colors a score goes through here (audit report + PDF, dashboards, audits list, QM
/// dashboard) so the thresholds live in one place only:
///   ≥ 90 ممتاز / Excellent (green) · ≥ 80 جيد جداً / Very Good (green) ·
///   ≥ 75 جيد / Good (amber) · below 75 خطورة عالية / High Risk (red).
/// (Replaced the old 90/85/75/60 label tiers + 85/60 color tiers, incl. "مقبول" / "ضعيف".)
///
/// The tier is decided on the value as the caller DISPLAYS it — pass the number of decimals the
/// view formats with — so a score shown as "75%" is never labeled High Risk. Rounding is
/// half-away-from-zero, the same as .NET's ToString("0.0") formatting of a decimal.
/// Display only: the score itself is computed elsewhere and untouched.
/// </summary>
public readonly record struct ScoreRating(ScoreTier Tier)
{
    // 2026-10-13: the tier edges as constants (executive home legend / counts read them) — same values as before.
    public const int ExcellentFrom = 90;
    /// <summary>Green from here (Excellent + Very Good).</summary>
    public const int GreenFrom = 80;
    /// <summary>Amber (Good) from here up to <see cref="GreenFrom"/>; below it = High Risk (red).</summary>
    public const int AmberFrom = 75;

    public static ScoreRating Of(decimal score, int displayDecimals)
    {
        var shown = Math.Round(score, displayDecimals, MidpointRounding.AwayFromZero);
        return new ScoreRating(shown switch
        {
            >= ExcellentFrom => ScoreTier.Excellent,
            >= GreenFrom => ScoreTier.VeryGood,
            >= AmberFrom => ScoreTier.Good,
            _ => ScoreTier.HighRisk
        });
    }

    /// <summary>Green band (Excellent or Very Good).</summary>
    public bool IsGreen => Tier is ScoreTier.Excellent or ScoreTier.VeryGood;

    // "خطورة عالية" is also the failed-item severity label ("High severity"), hence the context key.
    public string Label => Tier switch
    {
        ScoreTier.Excellent => UiText.T("ممتاز"),
        ScoreTier.VeryGood => UiText.T("جيد جداً"),
        ScoreTier.Good => UiText.T("جيد"),
        _ => UiText.TContext("rating", "خطورة عالية")
    };

    // site.css badge classes (.score-good/-mid/-bad) and the report progress bar (.score-bar-*).
    public string CssClass => IsGreen ? "score-good" : Tier == ScoreTier.Good ? "score-mid" : "score-bad";
    public string BarCssClass => IsGreen ? "score-bar-good" : Tier == ScoreTier.Good ? "score-bar-mid" : "score-bar-bad";

    /// <summary>2026-10-13: the token family — "success" / "warning" / "danger" (→ --rgb-{tone}-bg / -text / -border).</summary>
    public string Tone => IsGreen ? "success" : Tier == ScoreTier.Good ? "warning" : "danger";

    /// <summary>site.css --rgb-* token, for inline <c>rgb(var(...))</c> styles.</summary>
    public string CssVar => IsGreen ? "--rgb-success" : Tier == ScoreTier.Good ? "--rgb-warning" : "--rgb-danger";

    // 2026-10-12 (theme v2): green = success text (the accent is orange now, reserved for actions)
    /// <summary>Tailwind text color for a big standalone number.</summary>
    public string TextCssClass => IsGreen ? "text-[rgb(var(--rgb-success-text))]"
        : Tier == ScoreTier.Good ? "text-[rgb(var(--rgb-warning-text))]" : "text-[rgb(var(--rgb-danger-text))]";

    // Report ring / % text / pill colors (live report + PDF — always light). Same hues as the
    // light-theme .score-good/-mid/-bad and .score-bar-* in site.css; keep them in sync.
    public string RingColor => IsGreen ? "#10B981" : Tier == ScoreTier.Good ? "#F59E0B" : "#EF4444";
    public string TextColor => IsGreen ? "#047857" : Tier == ScoreTier.Good ? "#B45309" : "#B91C1C";
    public string BgColor => IsGreen ? "#D1FAE5" : Tier == ScoreTier.Good ? "#FEF3C7" : "#FEE2E2";
    public string BorderColor => IsGreen ? "#A7F3D0" : Tier == ScoreTier.Good ? "#FDE68A" : "#FECACA";
}
