using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Calibrations;

/// <summary>The field names stored in CalibrationEntry.OutOfRangeFields / WarningFields (comma list).</summary>
public static class CalibrationFields
{
    public const string Dose = nameof(Dose);
    public const string Yield = nameof(Yield);
    public const string Ratio = nameof(Ratio);
    public const string WaterTemp = nameof(WaterTemp);
    public const string Time = nameof(Time);
    public const string WaterTds = nameof(WaterTds);
    public const string RoastAge = nameof(RoastAge);

    public static string Join(IEnumerable<string> fields) => string.Join(",", fields);

    public static HashSet<string> Split(string? stored) =>
        (stored ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
}

/// <summary>The recipe targets an entry is judged against — taken from the live recipe when saving, and from the
/// entry's own snapshot afterwards (so editing a recipe never re-judges history).</summary>
public sealed record RecipeTargets(
    decimal DoseGrams, decimal YieldGrams, decimal Ratio, decimal WaterTempC,
    decimal DoseToleranceGrams, decimal YieldToleranceGrams, decimal TempToleranceC,
    int? MinTimeSeconds, int? MaxTimeSeconds, int? MinRestDays, int? MaxRestDays)
{
    public static RecipeTargets From(CoffeeRecipe r) => new(r.DoseGrams, r.YieldGrams, r.TargetRatio, r.WaterTempC,
        r.DoseToleranceGrams, r.YieldToleranceGrams, r.TempToleranceC, r.MinTimeSeconds, r.MaxTimeSeconds, r.MinRestDays, r.MaxRestDays);

    public static RecipeTargets FromSnapshot(CalibrationEntry e) => new(e.TargetDoseGrams, e.TargetYieldGrams, e.TargetRatio, e.TargetWaterTempC,
        e.DoseToleranceGrams, e.YieldToleranceGrams, e.TempToleranceC, e.TargetMinTimeSeconds, e.TargetMaxTimeSeconds, e.TargetMinRestDays, e.TargetMaxRestDays);

    /// <summary>Time is judged only when BOTH ends are set.</summary>
    public bool JudgesTime => MinTimeSeconds.HasValue && MaxTimeSeconds.HasValue;

    /// <summary>Roast age warns only when BOTH ends are set.</summary>
    public bool JudgesRest => MinRestDays.HasValue && MaxRestDays.HasValue;
}

public sealed record CalibrationInput(
    decimal DoseGrams, decimal YieldGrams, decimal WaterTempC, int TimeSeconds, int RoastAgeDays, decimal WaterTdsPpm, RecipeTargets Targets);

/// <summary>Display-only extraction hint (never stored).</summary>
public enum CalibrationHint
{
    None = 0,
    /// <summary>Yield above range or time below range → «سريع / ناقص استخلاص — نعّم الطحنة».</summary>
    TooFast = 1,
    /// <summary>Yield below range or time above range → «بطيء / زيادة استخلاص — خشّن الطحنة».</summary>
    TooSlow = 2
}

/// <summary>Display-only roast-age warning.</summary>
public enum RoastAgeWarning
{
    None = 0,
    /// <summary>«البن لسه ما ارتاحش».</summary>
    TooFresh = 1,
    /// <summary>«البن قديم».</summary>
    TooOld = 2
}

public sealed record CalibrationEvaluation(
    IReadOnlyList<string> FailingFields, IReadOnlyList<string> WarningFields, CalibrationResult SuggestedResult,
    CalibrationHint Hint, RoastAgeWarning RoastWarning);

/// <summary>
/// 2026-10-13: Coffee Calibration — THE judging rules (pure; the Create/Edit pages mirror them in JS for live
/// feedback only, the server always recomputes with this). Failing: dose / yield / water temp outside target ±
/// tolerance, time outside [min, max] (only when both are set), session water TDS outside the configured SCA range;
/// Ratio is flagged whenever dose or yield is (display only — it never fails on its own). Warning only: roast age
/// outside the rest window (both ends set). Suggested = Fail when anything fails.
/// </summary>
public interface ICalibrationEvaluator
{
    CalibrationEvaluation Evaluate(CalibrationInput input);
}

public sealed class CalibrationEvaluator : ICalibrationEvaluator
{
    private readonly CoffeeCalibrationOptions _options;

    public CalibrationEvaluator(CoffeeCalibrationOptions options) => _options = options;

    public CalibrationEvaluation Evaluate(CalibrationInput input)
    {
        var t = input.Targets;
        var failing = new List<string>();
        var warnings = new List<string>();

        var doseOff = Math.Abs(input.DoseGrams - t.DoseGrams) > t.DoseToleranceGrams;
        var yieldHigh = input.YieldGrams - t.YieldGrams > t.YieldToleranceGrams;
        var yieldLow = t.YieldGrams - input.YieldGrams > t.YieldToleranceGrams;
        var tempOff = Math.Abs(input.WaterTempC - t.WaterTempC) > t.TempToleranceC;
        var timeLow = t.JudgesTime && input.TimeSeconds < t.MinTimeSeconds!.Value;
        var timeHigh = t.JudgesTime && input.TimeSeconds > t.MaxTimeSeconds!.Value;
        var tdsOff = input.WaterTdsPpm < _options.WaterTdsMinPpm || input.WaterTdsPpm > _options.WaterTdsMaxPpm;

        if (doseOff) failing.Add(CalibrationFields.Dose);
        if (yieldHigh || yieldLow) failing.Add(CalibrationFields.Yield);
        if (doseOff || yieldHigh || yieldLow) failing.Add(CalibrationFields.Ratio);
        if (tempOff) failing.Add(CalibrationFields.WaterTemp);
        if (timeLow || timeHigh) failing.Add(CalibrationFields.Time);
        if (tdsOff) failing.Add(CalibrationFields.WaterTds);

        var roast = RoastAgeWarning.None;
        if (t.JudgesRest)
        {
            if (input.RoastAgeDays < t.MinRestDays!.Value) roast = RoastAgeWarning.TooFresh;
            else if (input.RoastAgeDays > t.MaxRestDays!.Value) roast = RoastAgeWarning.TooOld;
        }
        if (roast != RoastAgeWarning.None)
            warnings.Add(CalibrationFields.RoastAge);

        var fast = yieldHigh || timeLow;
        var slow = yieldLow || timeHigh;
        var hint = fast && !slow ? CalibrationHint.TooFast : slow && !fast ? CalibrationHint.TooSlow : CalibrationHint.None;

        return new CalibrationEvaluation(failing, warnings,
            failing.Count > 0 ? CalibrationResult.Fail : CalibrationResult.Pass, hint, roast);
    }

    /// <summary>Yield / dose, rounded to 2 decimals (stored on the entry). 0 when dose is 0.</summary>
    public static decimal Ratio(decimal yieldGrams, decimal doseGrams) =>
        doseGrams <= 0 ? 0 : Math.Round(yieldGrams / doseGrams, 2, MidpointRounding.AwayFromZero);

    /// <summary>A recipe's target ratio as the sheet writes it: 1 decimal for espresso-range ratios (40 / 18.5 → 2.2),
    /// whole numbers from 1:10 up (350 / 22 → 16). Display/target only — the ratio is never judged on its own.</summary>
    public static decimal TargetRatio(decimal doseGrams, decimal yieldGrams)
    {
        if (doseGrams <= 0)
            return 0;
        var raw = yieldGrams / doseGrams;
        return Math.Round(raw, raw >= 10 ? 0 : 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>Whole days between the roast date and the session's business date.</summary>
    public static int RoastAgeDays(DateOnly businessDate, DateOnly roastDate) => businessDate.DayNumber - roastDate.DayNumber;

    /// <summary>An override (result ≠ suggestion) needs a non-empty note.</summary>
    public static bool OverrideNeedsNote(CalibrationResult suggested, CalibrationResult chosen, string? note) =>
        suggested != chosen && string.IsNullOrWhiteSpace(note);
}
