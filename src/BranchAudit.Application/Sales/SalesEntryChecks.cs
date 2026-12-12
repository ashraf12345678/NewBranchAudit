namespace BranchAudit.Application.Sales;

/// <summary>
/// 2026-10-21: Sales — THE checks («فحص قبل التقفيل»). 2026-10-24: run on ONE SHIFT — the cashier can close the shift
/// («تقفيل الشيفت») only when every check passes; saving a draft is always allowed. Server-side here; wwwroot/js/sales-entry.js mirrors it on the form (keep in sync).
/// </summary>
public static class SalesEntryChecks
{
    /// <summary>السماحية في المقارنة: فرق ≤ 0.01 يعتبر مساوي.</summary>
    public const decimal Tolerance = 0.01m;

    public enum Check
    {
        ChannelsEqualGross = 0,
        PaymentsEqualGross = 1,
        AppsEqualAppsChannel = 2
    }

    public sealed record Result(Check Kind, bool Passed, decimal Expected, decimal Actual)
    {
        /// <summary>Actual − Expected (negative = ناقص، positive = زيادة).</summary>
        public decimal Difference => Actual - Expected;
    }

    public static bool Equal(decimal a, decimal b) => Math.Abs(a - b) <= Tolerance;

    /// <summary>
    /// القواعد (للشيفت): مجموع القنوات = إجمالي الشيفت، مجموع طرق الدفع = إجمالي الشيفت، ومجموع سطور التطبيقات = قناة
    /// «تطبيقات التوصيل». (القناة والدفع «عبر التطبيق» محسوبين من التطبيقات، فالفحص الأخير بيمسك أي فرق لو اتبعتت قيمة مختلفة.)
    /// </summary>
    public static IReadOnlyList<Result> Run(decimal gross, decimal channelsTotal, decimal paymentsTotal, decimal appsTotal,
        decimal appsChannelAmount) => new[]
    {
        new Result(Check.ChannelsEqualGross, Equal(channelsTotal, gross), gross, channelsTotal),
        new Result(Check.PaymentsEqualGross, Equal(paymentsTotal, gross), gross, paymentsTotal),
        new Result(Check.AppsEqualAppsChannel, Equal(appsTotal, appsChannelAmount), appsChannelAmount, appsTotal)
    };

    public static bool AllPass(IEnumerable<Result> results) => results.All(r => r.Passed);
}
