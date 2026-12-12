using System.Globalization;
using System.Text;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-21: Sales — «تصدير» of the daily and summary pages as CSV (UTF-8 with BOM so Excel opens the Arabic; same
/// convention as the other exports). Only writes what ISalesMetricsService computed — never recomputes a number.
/// </summary>
public static class SalesCsv
{
    private static string N(decimal? v) => v?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
    private static string I(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? "";

    private sealed class Writer
    {
        private readonly StringBuilder _sb = new();
        public void Line(params string[] cells) =>
            _sb.Append(string.Join(",", cells.Select(c => "\"" + (c ?? "").Replace("\"", "\"\"") + "\""))).Append("\r\n");
        public void Blank() => _sb.Append("\r\n");
        public byte[] Bytes() => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(_sb.ToString())).ToArray();
    }

    private static void Kpis(Writer w, SalesKpis k)
    {
        w.Line(UiText.T("إجمالي المبيعات"), UiText.T("عمولات التطبيقات"), UiText.T("الصافي بعد العمولة"), UiText.T("عدد الطلبات"),
            UiText.T("متوسط الطلب"), UiText.T("طلبات ملغية — العدد"), UiText.T("طلبات ملغية — القيمة"));
        w.Line(N(k.Gross), N(k.Commission), N(k.Net), I(k.Orders), N(k.AverageOrder), I(k.VoidCount), N(k.VoidAmount));
    }

    private static void Shares(Writer w, string title, IEnumerable<SalesShareRow> rows)
    {
        w.Blank();
        w.Line(title, UiText.T("المبلغ"), UiText.T("الطلبات"), "%");
        foreach (var r in rows)
            w.Line(r.Label, N(r.Amount), I(r.Orders), r.SharePercent.ToString("0.0", CultureInfo.InvariantCulture));
    }

    private static void Apps(Writer w, IEnumerable<SalesAppRowData> rows, SalesAppRowData? total)
    {
        w.Blank();
        w.Line(UiText.T("التطبيق"), UiText.T("الطلبات"), UiText.T("المبيعات"), UiText.T("النسبة"), UiText.T("العمولة"), UiText.T("الصافي"));
        foreach (var r in total is null ? rows : rows.Append(total))
            w.Line(r.Name, I(r.Orders), N(r.Amount), r.Rate?.ToString("0.##", CultureInfo.InvariantCulture) ?? "", N(r.Commission), N(r.Net));
    }

    private static void Cashiers(Writer w, IEnumerable<SalesCashierRowData> rows, SalesCashierRowData? total, bool withBranch)
    {
        w.Blank();
        w.Line(UiText.T("الكاشير"), withBranch ? UiText.T("الفرع") : UiText.T("الشيفت"), UiText.T("الطلبات"), UiText.T("المبيعات"),
            UiText.T("متوسط الطلب"), UiText.T("نقدي"), UiText.T("ملغي (عدد)"), UiText.T("ملغي (قيمة)"));
        foreach (var r in total is null ? rows : rows.Append(total))
            w.Line(r.Name, withBranch ? r.BranchName : r.Shift is { } s ? SalesText.Shift(s) : "", I(r.Orders), N(r.Sales), N(r.AverageOrder),
                N(r.Cash), I(r.VoidCount), N(r.VoidAmount));
    }

    public static byte[] Daily(SalesDailyData d)
    {
        var w = new Writer();
        w.Line(UiText.T("المبيعات اليومية"), d.Branch.Name, d.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            d.Entry is null ? UiText.T("مفيش تسجيل") : SalesText.Status(d.Entry.Status));
        Kpis(w, d.Current);
        Shares(w, UiText.T("القناة"), d.Channels);
        Shares(w, UiText.T("طريقة الدفع"), d.Payments);
        Apps(w, d.Apps, d.AppsTotal);
        Cashiers(w, d.Cashiers, d.CashiersTotal, withBranch: false);
        return w.Bytes();
    }

    public static byte[] Summary(SalesSummaryData d)
    {
        var w = new Writer();
        w.Line(UiText.T("ملخص المبيعات"), string.Join(" · ", d.Branches.Select(b => b.Name)),
            d.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " → " + d.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Kpis(w, d.Current);
        w.Blank();
        w.Line(new[] { UiText.T("اليوم") }.Concat(d.StackLegend.Select(l => l.Label)).Append(UiText.T("الإجمالي")).ToArray());
        foreach (var day in d.DailyByChannel)
            w.Line(new[] { day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }.Concat(day.Parts.Select(p => N(p.Amount))).Append(N(day.Total)).ToArray());
        Shares(w, UiText.T("طريقة الدفع"), d.Payments);
        Apps(w, d.Apps, d.AppsTotal);
        w.Blank();
        w.Line(UiText.T("الفرع"), UiText.T("الإجمالي"));
        foreach (var b in d.BranchBars)
            w.Line(b.Name, N(b.Total));
        Cashiers(w, d.TopCashiers, null, withBranch: true);
        return w.Bytes();
    }
}
