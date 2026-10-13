namespace BranchAudit.Application.Calibrations;

public enum CalibrationRatingLevel
{
    NeedsAttention = 0,
    Good = 1,
    Excellent = 2
}

/// <summary>«الهدر حسب نوع البن» level of one bean's share of the network waste.</summary>
public enum WasteShareLevel
{
    Low = 0,
    Normal = 1,
    High = 2
}

/// <summary>
/// 2026-10-13: Coffee Calibration — the monthly branch rating (one place; thresholds from CoffeeCalibrationOptions).
/// Excellent: pass rate ≥ ExcellentPassRate AND waste ≤ ExcellentMaxMonthlyWaste.
/// Good: (pass rate ≥ ExcellentPassRate AND waste ≤ GoodMaxMonthlyWaste) OR (pass rate ≥ GoodPassRate AND waste ≤ ExcellentMaxMonthlyWaste).
/// Otherwise NeedsAttention. Each entry (bean) counts as one calibration.
/// </summary>
public static class CalibrationRating
{
    public static decimal PassRate(int pass, int fail) => pass + fail == 0 ? 0m : (decimal)pass / (pass + fail);

    public static CalibrationRatingLevel Of(decimal passRate, decimal totalWasteGrams, CoffeeCalibrationOptions o)
    {
        if (passRate >= o.ExcellentPassRate && totalWasteGrams <= o.ExcellentMaxMonthlyWaste)
            return CalibrationRatingLevel.Excellent;
        if ((passRate >= o.ExcellentPassRate && totalWasteGrams <= o.GoodMaxMonthlyWaste)
            || (passRate >= o.GoodPassRate && totalWasteGrams <= o.ExcellentMaxMonthlyWaste))
            return CalibrationRatingLevel.Good;
        return CalibrationRatingLevel.NeedsAttention;
    }

    /// <summary>Share (0–1) of the network's monthly waste: ≥ 35% High, ≥ 20% Normal, else Low.</summary>
    public static WasteShareLevel ShareLevel(decimal share) =>
        share >= 0.35m ? WasteShareLevel.High : share >= 0.20m ? WasteShareLevel.Normal : WasteShareLevel.Low;
}
