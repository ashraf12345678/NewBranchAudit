using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-13: Coffee Calibration — one bean/recipe calibrated in a session (unique per session + recipe).
/// RoastAgeDays, Ratio, SuggestedResult, OutOfRangeFields and WarningFields are computed on the server by
/// ICalibrationEvaluator (the browser only mirrors it). The Target* columns are a snapshot of the recipe at save
/// time. Result may differ from SuggestedResult only with an OverrideNote (ResultOverridden = true).
/// </summary>
public class CalibrationEntry : BaseEntity
{
    public int CalibrationSessionId { get; set; }
    public CalibrationSession Session { get; set; } = null!;

    public int CoffeeRecipeId { get; set; }
    public CoffeeRecipe Recipe { get; set; } = null!;

    public DateOnly RoastDate { get; set; }
    public int RoastAgeDays { get; set; }

    public decimal WaterTempC { get; set; }
    public string GrindSize { get; set; } = string.Empty;
    public decimal DoseGrams { get; set; }
    public int TimeSeconds { get; set; }
    public decimal YieldGrams { get; set; }
    public decimal Ratio { get; set; }
    public decimal WasteGrams { get; set; }

    public CalibrationResult SuggestedResult { get; set; } = CalibrationResult.Pass;
    public CalibrationResult Result { get; set; } = CalibrationResult.Pass;
    public bool ResultOverridden { get; set; }
    public string? OverrideNote { get; set; }

    /// <summary>Comma list of failing fields (CalibrationFields names), e.g. "Yield,Ratio". Empty = none.</summary>
    public string OutOfRangeFields { get; set; } = string.Empty;

    /// <summary>Comma list of warning-only fields, e.g. "RoastAge". Empty = none.</summary>
    public string WarningFields { get; set; } = string.Empty;

    // ---- recipe snapshot (targets used for this entry) ----
    public CoffeeCategory TargetCategory { get; set; } = CoffeeCategory.Espresso;
    public BrewMethod TargetMethod { get; set; } = BrewMethod.Espresso;
    public decimal TargetDoseGrams { get; set; }
    public decimal TargetYieldGrams { get; set; }
    public decimal TargetRatio { get; set; }
    public decimal TargetWaterTempC { get; set; }
    public string TargetGrindSetting { get; set; } = string.Empty;
    public decimal DoseToleranceGrams { get; set; }
    public decimal YieldToleranceGrams { get; set; }
    public decimal TempToleranceC { get; set; }
    public int? TargetMinTimeSeconds { get; set; }
    public int? TargetMaxTimeSeconds { get; set; }
    public int? TargetMinRestDays { get; set; }
    public int? TargetMaxRestDays { get; set; }
}
