using System.Globalization;
using BranchAudit.Application.Calibrations;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

/// <summary>2026-10-13: Coffee Calibration — UI labels and number formats (one place for every calibration page).</summary>
public static class CalibrationText
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Shift(CalibrationShift s) => s switch
    {
        CalibrationShift.Morning => UiText.T("الفترة الصباحية"),
        CalibrationShift.Afternoon => UiText.T("الفترة المسائية 1"),
        _ => UiText.T("الفترة المسائية 2")
    };

    /// <summary>Short chip label: الصباحية / المسائية 1 / المسائية 2.</summary>
    public static string ShiftShort(CalibrationShift s) => s switch
    {
        CalibrationShift.Morning => UiText.T("الصباحية"),
        CalibrationShift.Afternoon => UiText.T("المسائية 1"),
        _ => UiText.T("المسائية 2")
    };

    public static string Category(CoffeeCategory c) => c == CoffeeCategory.Espresso ? UiText.T("إسبريسو") : UiText.T("فلتر");

    public static string Method(BrewMethod m) => m switch
    {
        BrewMethod.Espresso => UiText.T("إسبريسو"),
        BrewMethod.V60 => "V60",
        _ => "Chemex"
    };

    public static string Result(CalibrationResult r) => r == CalibrationResult.Pass ? UiText.T("مقبول") : UiText.T("غير مقبول");

    public static string Rating(CalibrationRatingLevel r) => r switch
    {
        CalibrationRatingLevel.Excellent => UiText.T("ممتاز"),
        CalibrationRatingLevel.Good => UiText.T("جيد"),
        _ => UiText.T("يحتاج متابعة")
    };

    /// <summary>Pill tone class (site.css badge-status): success / info / danger.</summary>
    public static string RatingTone(CalibrationRatingLevel r) => r switch
    {
        CalibrationRatingLevel.Excellent => "cc-tone-success",
        CalibrationRatingLevel.Good => "cc-tone-info",
        _ => "cc-tone-danger"
    };

    public static string ShareLevel(WasteShareLevel l) => l switch
    {
        WasteShareLevel.High => UiText.T("مرتفع"),
        WasteShareLevel.Normal => UiText.T("معتدل"),
        _ => UiText.T("منخفض")
    };

    public static string? Hint(CalibrationHint h) => h switch
    {
        CalibrationHint.TooFast => UiText.T("سريع / ناقص استخلاص — نعّم الطحنة"),
        CalibrationHint.TooSlow => UiText.T("بطيء / زيادة استخلاص — خشّن الطحنة"),
        _ => null
    };

    public static string? RoastWarning(RoastAgeWarning w) => w switch
    {
        RoastAgeWarning.TooFresh => UiText.T("البن لسه ما ارتاحش"),
        RoastAgeWarning.TooOld => UiText.T("البن قديم"),
        _ => null
    };

    /// <summary>"1:2.1" — trailing zero kept to one decimal (1:15, 1:2.0).</summary>
    public static string Ratio(decimal ratio) => "1:" + (ratio >= 10 ? ratio.ToString("0.#", Inv) : ratio.ToString("0.0#", Inv));

    public static string Grams(decimal g) => g.ToString("0.#", Inv);

    public static string Num(decimal v) => v.ToString("0.#", Inv);

    /// <summary>Seconds as "27" (under a minute) or "3:05".</summary>
    public static string Time(int seconds) => seconds < 60 ? seconds.ToString(Inv) : $"{seconds / 60}:{seconds % 60:00}";

    public static string TimeUnit(int seconds) => seconds < 60 ? UiText.T("ث") : UiText.T("د");

    public static string Percent(decimal rate) => (rate * 100).ToString("0.0", Inv) + "%";
}
