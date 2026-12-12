namespace BranchAudit.Application.Sales;

/// <summary>2026-10-21: Sales — display thresholds that are business rules (one place).</summary>
public static class SalesRules
{
    /// <summary>نسبة إلغاء الكاشير اللي بتتعلّم بالأحمر في «أعلى 5 كاشير»: 4% فأكتر.</summary>
    public const decimal HighCancelRatePercent = 4m;

    public static bool IsHighCancelRate(decimal ratePercent) => ratePercent >= HighCancelRatePercent;

    /// <summary>
    /// 2026-10-24: مدير الفرع يقدر يعتمد اليوم لما يكون فيه شيفت واحد على الأقل، وكل الشيفتات اللي اتفتحت اتقفلت
    /// (فرع مش بيشتغل ليلي مثلًا مش لازم يبقى عنده شيفت ليلي).
    /// </summary>
    public static bool CanApproveDay(IReadOnlyCollection<BranchAudit.Domain.Enums.SalesShiftStatus> shifts) =>
        shifts.Count > 0 && shifts.All(s => s == BranchAudit.Domain.Enums.SalesShiftStatus.Closed);
}
