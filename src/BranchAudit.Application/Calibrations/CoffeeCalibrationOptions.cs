namespace BranchAudit.Application.Calibrations;

/// <summary>
/// 2026-10-13: Coffee Calibration — appsettings «CoffeeCalibration». Water limits follow the SCA water standard
/// (target 150 ppm, acceptable 75–250). Rating thresholds are read by <see cref="CalibrationRating"/> only.
/// </summary>
public sealed class CoffeeCalibrationOptions
{
    public const string SectionName = "CoffeeCalibration";

    public decimal WaterTdsMinPpm { get; set; } = 75m;
    public decimal WaterTdsMaxPpm { get; set; } = 250m;
    public decimal WaterTdsTargetPpm { get; set; } = 150m;

    /// <summary>One entry with more waste than this (grams) is an alert on the network page.</summary>
    public decimal HighWasteGrams { get; set; } = 100m;

    public decimal ExcellentPassRate { get; set; } = 0.85m;
    public decimal GoodPassRate { get; set; } = 0.70m;
    public decimal ExcellentMaxMonthlyWaste { get; set; } = 100m;
    public decimal GoodMaxMonthlyWaste { get; set; } = 200m;
}
