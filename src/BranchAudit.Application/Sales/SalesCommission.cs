namespace BranchAudit.Application.Sales;

/// <summary>
/// 2026-10-21: Sales («المبيعات») — THE commission rule. Used by the entry save (snapshot per app line), the live
/// preview and every report; never recompute a commission or a net anywhere else.
/// The form's wwwroot/js/sales-entry.js mirrors <see cref="Commission"/> for live feedback only — keep in sync.
/// </summary>
public static class SalesCommission
{
    /// <summary>
    /// عمولة سطر التطبيق = تقريب (المبلغ × النسبة ÷ 100) لخانتين عشريتين (تقريب للأبعد عن الصفر عند النص).
    /// النسبة مخزنة كنسبة مئوية (18 = 18%).
    /// </summary>
    public static decimal Commission(decimal amount, decimal ratePercent) =>
        Math.Round(amount * ratePercent / 100m, 2, MidpointRounding.AwayFromZero);

    /// <summary>الصافي بعد العمولة = الإجمالي − مجموع عمولات التطبيقات.</summary>
    public static decimal Net(decimal gross, decimal totalCommission) => gross - totalCommission;

    /// <summary>
    /// النسبة السارية في يوم معيّن = آخر نسبة تاريخ سريانها ≤ اليوم. مفيش نسبة سارية (كل النسب لسه جاية) → null.
    /// </summary>
    public static decimal? RateOn(IEnumerable<(DateOnly EffectiveFrom, decimal Rate)> history, DateOnly day) =>
        history.Where(h => h.EffectiveFrom <= day)
            .OrderByDescending(h => h.EffectiveFrom)
            .Select(h => (decimal?)h.Rate)
            .FirstOrDefault();

    /// <summary>متوسط الطلب = الإجمالي ÷ عدد الطلبات (0 لو مفيش طلبات).</summary>
    public static decimal AverageOrder(decimal gross, int orders) =>
        orders > 0 ? Math.Round(gross / orders, 2, MidpointRounding.AwayFromZero) : 0m;
}
