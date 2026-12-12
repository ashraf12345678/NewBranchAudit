using System.Globalization;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-21: Sales («المبيعات») — every label, colour token and number format of the sales pages, in one place.
/// Colours are CSS custom properties (site.css): channels --rgb-chan-*, payment methods --rgb-pay-*, delivery apps
/// --rgb-app-{SalesApp.Color}. Views never hard-code a hex, a channel name or a currency.
/// </summary>
public static class SalesText
{
    public static readonly SalesChannel[] Channels =
        { SalesChannel.DineIn, SalesChannel.Takeaway, SalesChannel.DirectDelivery, SalesChannel.DeliveryApps };

    /// <summary>The channels the user types (DeliveryApps = the sum of the app lines).</summary>
    public static readonly SalesChannel[] TypedChannels = { SalesChannel.DineIn, SalesChannel.Takeaway, SalesChannel.DirectDelivery };

    public static readonly SalesPaymentMethod[] PaymentMethods =
        { SalesPaymentMethod.Cash, SalesPaymentMethod.Card, SalesPaymentMethod.InstaPay, SalesPaymentMethod.Wallet, SalesPaymentMethod.ViaApp };

    public static readonly SalesShift[] Shifts = { SalesShift.Morning, SalesShift.Evening, SalesShift.Night };

    public static readonly SalesSettlementCycle[] SettlementCycles =
        { SalesSettlementCycle.Weekly, SalesSettlementCycle.BiWeekly, SalesSettlementCycle.Monthly };

    /// <summary>The fixed app palette («اللون» in the settings drawer). Keys are stored in SalesApp.Color.</summary>
    public static readonly string[] AppColors = { "red", "orange", "purple", "teal", "navy", "gold" };

    // The *Ar labels are the fixed Arabic wording (= the resource keys, and the Excel template's / parser's labels,
    // which stay Arabic in both UI languages). The plain ones are localized for the screen.

    public static string ChannelAr(SalesChannel c) => c switch
    {
        SalesChannel.Takeaway => "تيك أواي",
        SalesChannel.DirectDelivery => "ديليفري مباشر",
        SalesChannel.DeliveryApps => "تطبيقات التوصيل",
        _ => "صالة"
    };

    public static string Channel(SalesChannel c) => UiText.T(ChannelAr(c));

    /// <summary>Query-string key of a channel tab (daily / summary pages).</summary>
    public static string ChannelKey(SalesChannel c) => c switch
    {
        SalesChannel.Takeaway => "takeaway",
        SalesChannel.DirectDelivery => "direct",
        SalesChannel.DeliveryApps => "apps",
        _ => "dinein"
    };

    public static SalesChannel? ParseChannel(string? key) =>
        Channels.Cast<SalesChannel?>().FirstOrDefault(c => ChannelKey(c!.Value) == key);

    /// <summary>CSS custom property of a channel colour (site.css, light + dark).</summary>
    public static string ChannelTone(SalesChannel c) => "--rgb-chan-" + ChannelKey(c);

    public static string PaymentAr(SalesPaymentMethod m) => m switch
    {
        SalesPaymentMethod.Card => "فيزا",
        SalesPaymentMethod.InstaPay => "إنستا باي",
        SalesPaymentMethod.Wallet => "محفظة (فودافون كاش…)",
        SalesPaymentMethod.ViaApp => "عبر التطبيق",
        _ => "نقدي"
    };

    public static string Payment(SalesPaymentMethod m) => UiText.T(PaymentAr(m));

    /// <summary>Short label (charts / narrow tables).</summary>
    public static string PaymentShort(SalesPaymentMethod m) => m == SalesPaymentMethod.Wallet ? UiText.T("محفظة") : Payment(m);

    public static string PaymentKey(SalesPaymentMethod m) => m switch
    {
        SalesPaymentMethod.Card => "card",
        SalesPaymentMethod.InstaPay => "instapay",
        SalesPaymentMethod.Wallet => "wallet",
        SalesPaymentMethod.ViaApp => "app",
        _ => "cash"
    };

    public static SalesPaymentMethod? ParsePayment(string? key) =>
        PaymentMethods.Cast<SalesPaymentMethod?>().FirstOrDefault(m => PaymentKey(m!.Value) == key);

    public static string PaymentTone(SalesPaymentMethod m) => "--rgb-pay-" + PaymentKey(m);

    public static string ShiftAr(SalesShift s) => s switch
    {
        SalesShift.Evening => "مسائي",
        SalesShift.Night => "ليلي",
        _ => "صباحي"
    };

    public static string Shift(SalesShift s) => UiText.T(ShiftAr(s));

    public static string ShiftKey(SalesShift s) => s switch
    {
        SalesShift.Evening => "evening",
        SalesShift.Night => "night",
        _ => "morning"
    };

    public static SalesShift? ParseShift(string? key) =>
        Shifts.Cast<SalesShift?>().FirstOrDefault(s => ShiftKey(s!.Value) == key);

    public static string Settlement(SalesSettlementCycle c) => c switch
    {
        SalesSettlementCycle.BiWeekly => UiText.T("كل أسبوعين"),
        SalesSettlementCycle.Monthly => UiText.T("شهري"),
        _ => UiText.T("أسبوعي")
    };

    /// <summary>Day status (approved by the branch manager or not).</summary>
    public static string Status(SalesEntryStatus s) => s == SalesEntryStatus.Approved ? UiText.T("معتمد") : UiText.T("لم يُعتمد بعد");

    /// <summary>2026-10-24: shift status (the cashier's draft or closed).</summary>
    public static string ShiftStatus(SalesShiftStatus s) => s == SalesShiftStatus.Closed ? UiText.T("مقفول") : UiText.T("مسودة · لسه مفتوح");

    public static string AppName(SalesApp app) => UiLanguage.Pick(app.NameAr, app.NameEn);

    /// <summary>A palette key → its CSS custom property (unknown keys fall back to the first colour).</summary>
    public static string AppTone(string? color) => "--rgb-app-" + (AppColors.Contains(color) ? color : AppColors[0]);

    public static string ColorLabel(string color) => color switch
    {
        "red" => UiText.T("أحمر"),
        "orange" => UiText.T("برتقالي"),
        "purple" => UiText.T("بنفسجي"),
        "teal" => UiText.T("أخضر مزرق"),
        "navy" => UiText.T("كحلي"),
        _ => UiText.T("ذهبي")
    };

    // ---- numbers (Latin digits everywhere; wrapped in <span dir="ltr"> only when mixed with Latin text) ----

    public static string Amount(decimal v) => MoneyText.Amount(v);
    public static string Int(int v) => v.ToString("#,0", CultureInfo.InvariantCulture);
    public static string Rate(decimal ratePercent) => ratePercent.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>«16.0%» — one decimal.</summary>
    public static string Pct(decimal part, decimal whole) =>
        (whole == 0 ? 0m : part / whole * 100m).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>A % change (ISalesMetricsService.Change) as «▲ 6.2%» / «▼ 12.5%»; null = nothing to compare.</summary>
    public static (string Text, bool Up)? Delta(decimal? changePercent) =>
        changePercent is decimal c
            ? ((c >= 0 ? "▲ " : "▼ ") + Math.Abs(c).ToString("0.0", CultureInfo.InvariantCulture) + "%", c >= 0)
            : null;

    /// <summary>«—» for a number that does not exist under the current filters.</summary>
    public static string AmountOrDash(decimal? v) => v is decimal d ? Amount(d) : "—";
    public static string IntOrDash(int? v) => v is int i ? Int(i) : "—";

    /// <summary>CSS width (percent of the largest bar) for the plain HTML bar charts: «42.5%».</summary>
    public static string Width(decimal value, decimal max) =>
        (max <= 0 ? 0m : Math.Min(100m, Math.Round(value / max * 100m, 1))).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    /// <summary>Summary period heading: «يونيو 2026» for a calendar month, else «01/06 – 15/06/2026».</summary>
    public static string Period(DateOnly from, DateOnly to) =>
        from.Day == 1 && to == from.AddMonths(1).AddDays(-1) ? MonthYear(from)
        : from == to ? Date(from)
        : $"{from.ToString("dd/MM", CultureInfo.InvariantCulture)} – {Date(to)}";

    /// <summary>A 0–100 share with one decimal: «38.0%».</summary>
    public static string Share(decimal percent) => percent.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    public static string Date(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>«الأربعاء 21 أكتوبر 2026» in Arabic, "Wednesday 21 October 2026" in English.</summary>
    public static string LongDate(DateOnly d) => d.ToString("dddd d MMMM yyyy", Models.QmDashboardFormat.DisplayCulture);

    /// <summary>«يونيو 2026».</summary>
    public static string MonthYear(DateOnly d) => d.ToString("MMMM yyyy", Models.QmDashboardFormat.DisplayCulture);

    /// <summary>Weekday name («الجمعة»).</summary>
    public static string Weekday(DayOfWeek day) =>
        Models.QmDashboardFormat.DisplayCulture.DateTimeFormat.GetDayName(day);

    /// <summary>Initials for the cashier avatar («أحمد سمير» → «أس»).</summary>
    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "؟",
            1 => parts[0][..Math.Min(2, parts[0].Length)],
            _ => string.Concat(parts[0][0], parts[1][0])
        };
    }
}
