using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-13: Coffee Calibration — «الوصفة القياسية» of one bean + method, owned by the QualityManager
/// (ManageCoffeeRecipes). Targets + tolerances are copied onto every CalibrationEntry when it is saved, so
/// editing a recipe never rewrites history. Time range and rest window are optional: when null the value is
/// recorded but not judged. UpdatedAt/UpdatedBy (BaseEntity) = who last edited it. Soft delete via IsActive.
/// </summary>
public class CoffeeRecipe : BaseEntity
{
    public int CoffeeBeanId { get; set; }
    public CoffeeBean Bean { get; set; } = null!;

    public CoffeeCategory Category { get; set; } = CoffeeCategory.Espresso;
    public BrewMethod Method { get; set; } = BrewMethod.Espresso;

    public decimal DoseGrams { get; set; }

    /// <summary>Espresso: beverage grams out. Filter: water grams in.</summary>
    public decimal YieldGrams { get; set; }

    /// <summary>= YieldGrams / DoseGrams (kept in sync by the recipes screen).</summary>
    public decimal TargetRatio { get; set; }

    public decimal WaterTempC { get; set; }

    /// <summary>Free text — grinder setting ("1.5") or a description ("Medium-Coarse").</summary>
    public string GrindSetting { get; set; } = string.Empty;

    public int? MinTimeSeconds { get; set; }
    public int? MaxTimeSeconds { get; set; }

    public decimal DoseToleranceGrams { get; set; } = 0.5m;
    public decimal YieldToleranceGrams { get; set; } = 2.0m;
    public decimal TempToleranceC { get; set; } = 1.0m;

    /// <summary>Roast freshness window (days since roast) — warning only, never fails an entry.</summary>
    public int? MinRestDays { get; set; }
    public int? MaxRestDays { get; set; }

    public bool IsActive { get; set; } = true;
}
