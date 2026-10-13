using BranchAudit.Application.Calibrations;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1 — CoffeeRecipesController + CalibrationsController.

// ---------------- «الوصفات القياسية» ----------------

public class CoffeeRecipeRow
{
    public int Id { get; set; }
    public string BeanName { get; set; } = string.Empty;
    public CoffeeCategory Category { get; set; }
    public BrewMethod Method { get; set; }
    public decimal TargetRatio { get; set; }
    public decimal WaterTempC { get; set; }
    public string GrindSetting { get; set; } = string.Empty;
    public decimal DoseGrams { get; set; }
    public decimal YieldGrams { get; set; }
    public int? MinTimeSeconds { get; set; }
    public int? MaxTimeSeconds { get; set; }
    public int? MinRestDays { get; set; }
    public int? MaxRestDays { get; set; }
    public decimal DoseToleranceGrams { get; set; }
    public decimal YieldToleranceGrams { get; set; }
    public decimal TempToleranceC { get; set; }
    public bool IsActive { get; set; }
    public int EntryCount { get; set; }
}

public class CoffeeRecipesIndexViewModel
{
    public List<CoffeeRecipeRow> Espresso { get; set; } = new();
    public List<CoffeeRecipeRow> Filter { get; set; } = new();
}

public class CoffeeBeanOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class CoffeeRecipeFormViewModel
{
    public int? Id { get; set; }

    /// <summary>0 = a new bean (NewBeanNameAr / NewBeanNameEn).</summary>
    public int CoffeeBeanId { get; set; }
    public string? NewBeanNameAr { get; set; }
    public string? NewBeanNameEn { get; set; }

    public CoffeeCategory Category { get; set; } = CoffeeCategory.Espresso;
    public BrewMethod Method { get; set; } = BrewMethod.Espresso;
    public decimal? DoseGrams { get; set; }
    public decimal? YieldGrams { get; set; }
    public decimal? WaterTempC { get; set; }
    public string GrindSetting { get; set; } = string.Empty;
    public int? MinTimeSeconds { get; set; }
    public int? MaxTimeSeconds { get; set; }
    public decimal DoseToleranceGrams { get; set; } = 0.5m;
    public decimal YieldToleranceGrams { get; set; } = 2.0m;
    public decimal TempToleranceC { get; set; } = 1.0m;
    public int? MinRestDays { get; set; }
    public int? MaxRestDays { get; set; }
    public bool IsActive { get; set; } = true;

    public List<CoffeeBeanOption> Beans { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

// ---------------- branch page ----------------

public class CalibrationEntryView
{
    public string BeanName { get; set; } = string.Empty;
    public CoffeeCategory Category { get; set; }
    public BrewMethod Method { get; set; }
    public DateOnly RoastDate { get; set; }
    public int RoastAgeDays { get; set; }
    public decimal WaterTempC { get; set; }
    public string GrindSize { get; set; } = string.Empty;
    public decimal DoseGrams { get; set; }
    public int TimeSeconds { get; set; }
    public decimal YieldGrams { get; set; }
    public decimal Ratio { get; set; }
    public decimal WasteGrams { get; set; }
    public CalibrationResult Result { get; set; }
    public CalibrationResult SuggestedResult { get; set; }
    public bool ResultOverridden { get; set; }
    public string? OverrideNote { get; set; }
    public HashSet<string> Failing { get; set; } = new();
    public HashSet<string> Warnings { get; set; } = new();
    public string? Hint { get; set; }
    public string? RoastWarning { get; set; }

    public bool Fails(string field) => Failing.Contains(field);
    public bool Warns(string field) => Warnings.Contains(field);
}

public class CalibrationSessionView
{
    public int Id { get; set; }
    public DateOnly BusinessDate { get; set; }
    public CalibrationShift Shift { get; set; }
    public string BaristaName { get; set; } = string.Empty;
    public decimal WaterTdsPpm { get; set; }
    public bool WaterTdsOut { get; set; }
    public bool CanEdit { get; set; }
    public List<CalibrationEntryView> Entries { get; set; } = new();
}

public class CalibrationBranchViewModel
{
    public bool HasBranch { get; set; } = true;
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public DateOnly Month { get; set; }
    public bool IsCurrentMonth { get; set; }
    public string Filter { get; set; } = "all";

    /// <summary>Opened from the network page (QM) — shows «كل الفروع» back link.</summary>
    public bool FromNetwork { get; set; }
    public bool CanSubmit { get; set; }

    public HashSet<CalibrationShift> TodayShifts { get; set; } = new();
    public CalibrationShift? NextShift { get; set; }
    public CalibrationMonthStats Stats { get; set; } = new();
    public CoffeeCalibrationOptions Options { get; set; } = new();

    public List<CoffeeRecipeRow> EspressoRecipes { get; set; } = new();
    public List<CoffeeRecipeRow> FilterRecipes { get; set; } = new();
    public List<CalibrationSessionView> Sessions { get; set; } = new();
}

// ---------------- network page ----------------

public class CalibrationAlert
{
    /// <summary>no-session / high-waste / water-tds.</summary>
    public string Kind { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public int? BranchId { get; set; }
}

public class CalibrationNetworkViewModel
{
    public DateOnly Month { get; set; }
    public bool IsCurrentMonth { get; set; }
    public CoffeeCalibrationOptions Options { get; set; } = new();
    public List<CalibrationBranchRow> Rows { get; set; } = new();
    public List<CalibrationBeanWaste> BeanWaste { get; set; } = new();
    public List<CalibrationAlert> Alerts { get; set; } = new();
    public bool CanManageRecipes { get; set; }

    public int BranchCount => Rows.Count;
    public int LoggedToday => Rows.Count(r => r.TodayShifts.Count > 0);
    public int SessionsToday => Rows.Sum(r => r.TodayShifts.Count);
    public int Pass => Rows.Sum(r => r.Month.Pass);
    public int Fail => Rows.Sum(r => r.Month.Fail);
    public decimal PassRate => CalibrationRating.PassRate(Pass, Fail);
    public decimal Waste => Rows.Sum(r => r.Month.TotalWasteGrams);
    public int RatingCount(CalibrationRatingLevel level) => Rows.Count(r => r.Month.Rating == level);
}

// ---------------- Create / Edit ----------------

public class CalibrationEntryInput
{
    public int CoffeeRecipeId { get; set; }
    public bool Selected { get; set; }
    public DateOnly? RoastDate { get; set; }
    public decimal? WaterTempC { get; set; }
    public string? GrindSize { get; set; }
    public decimal? DoseGrams { get; set; }

    /// <summary>"27" (seconds) or "3:05" (minutes:seconds).</summary>
    public string? Time { get; set; }
    public decimal? YieldGrams { get; set; }
    public decimal? WasteGrams { get; set; }

    /// <summary>null = take the suggestion.</summary>
    public CalibrationResult? Result { get; set; }
    public string? OverrideNote { get; set; }
}

/// <summary>One active recipe the form can calibrate (+ its targets, also sent to the JS mirror as JSON).</summary>
public class CalibrationRecipeOption
{
    public int Id { get; set; }
    public string BeanName { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public CoffeeCategory Category { get; set; }
    public BrewMethod Method { get; set; }
    public decimal Dose { get; set; }
    public decimal Yield { get; set; }
    public decimal Ratio { get; set; }
    public decimal Temp { get; set; }
    public string Grind { get; set; } = string.Empty;
    public decimal DoseTol { get; set; }
    public decimal YieldTol { get; set; }
    public decimal TempTol { get; set; }
    public int? MinTime { get; set; }
    public int? MaxTime { get; set; }
    public int? MinRest { get; set; }
    public int? MaxRest { get; set; }
}

public class CalibrationFormViewModel
{
    /// <summary>Set on Edit.</summary>
    public int? SessionId { get; set; }
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public DateOnly BusinessDate { get; set; }
    public CalibrationShift? Shift { get; set; }
    public string? BaristaName { get; set; }
    public decimal? WaterTdsPpm { get; set; }
    public List<CalibrationEntryInput> Entries { get; set; } = new();

    public List<CalibrationRecipeOption> Recipes { get; set; } = new();
    public HashSet<CalibrationShift> LoggedShifts { get; set; } = new();
    public CoffeeCalibrationOptions Options { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}
