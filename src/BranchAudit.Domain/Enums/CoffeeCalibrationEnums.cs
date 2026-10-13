namespace BranchAudit.Domain.Enums;

// 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1. All stored as strings; the zero value is the
// default (rule 5) and new values are only ever appended.

/// <summary>Recipe family — the two sections of «الوصفات القياسية».</summary>
public enum CoffeeCategory
{
    Espresso = 0,
    Filter = 1
}

/// <summary>Brewing method of a recipe.</summary>
public enum BrewMethod
{
    Espresso = 0,
    V60 = 1,
    Chemex = 2
}

/// <summary>The three daily shifts — one calibration session per branch per shift per day.</summary>
public enum CalibrationShift
{
    Morning = 0,   // الفترة الصباحية
    Afternoon = 1, // الفترة المسائية 1
    Evening = 2    // الفترة المسائية 2
}

/// <summary>Quality result of one calibrated bean — Pass/Fail like the old sheet (no sensory/EY scoring).</summary>
public enum CalibrationResult
{
    Pass = 0,
    Fail = 1
}
