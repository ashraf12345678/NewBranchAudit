using System.Globalization;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-11-22: Inventory («المخزن») — every label, tone and number format of the inventory pages, in one place.
/// Tones are the shared status classes (inv-tone-*: success / warning / danger / info / muted / accent), never a hex.
/// *Ar = the fixed Arabic wording (= the resource key); the plain ones are localized.
/// </summary>
public static class InventoryText
{
    public static readonly ItemCategory[] Categories =
        { ItemCategory.Food, ItemCategory.SemiFinishGoods, ItemCategory.Beverage, ItemCategory.Packaging, ItemCategory.Consumable, ItemCategory.Products };

    public static readonly StockRequestKind[] Kinds = { StockRequestKind.Regular, StockRequestKind.Bakery, StockRequestKind.Extra };

    public static string CategoryAr(ItemCategory c) => c switch
    {
        ItemCategory.SemiFinishGoods => "نصف مصنّع",
        ItemCategory.Beverage => "مشروبات",
        ItemCategory.Packaging => "تغليف",
        ItemCategory.Consumable => "مستهلكات",
        ItemCategory.Products => "منتجات",
        _ => "أغذية"
    };

    public static string Category(ItemCategory c) => UiText.T(CategoryAr(c));

    public static string KindAr(StockRequestKind k) => k switch
    {
        StockRequestKind.Bakery => "مخبوزات",
        StockRequestKind.Extra => "طلب إضافي",
        _ => "طلب عادي"
    };

    public static string Kind(StockRequestKind k) => UiText.T(KindAr(k));

    public static string Priority(StockRequestPriority p) => p == StockRequestPriority.Urgent ? UiText.T("عاجل") : UiText.T("عادي");

    public static string StatusAr(StockRequestStatus s) => s switch
    {
        StockRequestStatus.Draft => "مسودة",
        StockRequestStatus.Submitted => "جديد",
        StockRequestStatus.Approved => "قيد التجهيز",
        StockRequestStatus.Shipped => "في الطريق",
        StockRequestStatus.Received => "تم الاستلام",
        StockRequestStatus.ReceivedWithDifferences => "استلام بفروقات",
        StockRequestStatus.Rejected => "مرفوض",
        _ => "ملغي"
    };

    public static string Status(StockRequestStatus s) => UiText.T(StatusAr(s));

    /// <summary>open = accent outline, in progress = warning, on the way = info, done = success, differences / rejected = danger.</summary>
    public static string StatusTone(StockRequestStatus s) => s switch
    {
        StockRequestStatus.Submitted => "inv-tone-accent",
        StockRequestStatus.Approved => "inv-tone-warning",
        StockRequestStatus.Shipped => "inv-tone-info",
        StockRequestStatus.Received => "inv-tone-success",
        StockRequestStatus.ReceivedWithDifferences or StockRequestStatus.Rejected => "inv-tone-danger",
        _ => "inv-tone-muted"
    };

    public static string MovementAr(StockMovementType t) => t switch
    {
        StockMovementType.Adjustment => "تسوية جرد",
        StockMovementType.Wastage => "هالك",
        StockMovementType.RequestShipment => "شحن لفرع",
        StockMovementType.RequestReceipt => "استلام من المخزن",
        // 2026-11-28: phase 2
        StockMovementType.BranchSale => "مبيعات الفرع",
        StockMovementType.WastageOverStock => "هالك (زيادة مخزون)",
        StockMovementType.WastageOverProduction => "هالك (زيادة إنتاج)",
        StockMovementType.ExternalDamage => "تلف خارجي",
        StockMovementType.InternalDamage => "تلف داخلي",
        StockMovementType.TransferOut => "تحويل لفرع",
        StockMovementType.TransferIn => "تحويل من فرع",
        StockMovementType.CountAdjustment => "تسوية الجرد اليومي",
        StockMovementType.OpeningBalance => "رصيد افتتاحي",
        _ => "استلام من مورد"
    };

    public static string Movement(StockMovementType t) => UiText.T(MovementAr(t));

    /// <summary>Quantity in the UOM unit: up to 3 decimals, no trailing zeros («6», «1.5», «0.25»).</summary>
    public static string Qty(decimal q) => q.ToString("#,0.###", CultureInfo.InvariantCulture);

    /// <summary>Same, for an input value (no thousands separator).</summary>
    public static string QtyInput(decimal? q) => q is decimal d ? d.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

    public static string Date(DateOnly d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>«الأربعاء 25 نوفمبر 2026».</summary>
    public static string LongDate(DateOnly d) => d.ToString("dddd d MMMM yyyy", Models.QmDashboardFormat.DisplayCulture);

    /// <summary>A stored UTC time in business time: «اليوم 10:42 ص», «أمس 2:30 م», or «23/11 2:30 م».</summary>
    public static string When(DateTime? utc)
    {
        if (utc is not DateTime u) return "—";
        var local = AppClock.ToBusinessTime(u);
        var day = DateOnly.FromDateTime(local);
        var time = local.ToString("h:mm tt", Models.QmDashboardFormat.DisplayCulture);
        if (day == AppClock.Today) return UiText.T("اليوم {0}", time);
        if (day == AppClock.Today.AddDays(-1)) return UiText.T("أمس {0}", time);
        return day.ToString("dd/MM", CultureInfo.InvariantCulture) + " " + time;
    }

    /// <summary>«اليوم» / «غدًا» / «أمس» / weekday name this week / the date.</summary>
    public static string RelativeDay(DateOnly? d)
    {
        if (d is not DateOnly day) return "—";
        var diff = day.DayNumber - AppClock.Today.DayNumber;
        return diff switch
        {
            0 => UiText.T("اليوم"),
            1 => UiText.T("غدًا"),
            -1 => UiText.T("أمس"),
            > 1 and < 7 => Models.QmDashboardFormat.DisplayCulture.DateTimeFormat.GetDayName(day.DayOfWeek),
            _ => Date(day)
        };
    }

    // ---------------------------------------------------------------- 2026-11-28: phase 2

    /// <summary>One line per close problem of a «جرد اليوم» row (BranchInventoryFormula.CloseIssues).</summary>
    public static string RowIssue(Application.Inventory.BranchInventoryRowIssue issue) => issue switch
    {
        Application.Inventory.BranchInventoryRowIssue.InvalidQuantity => UiText.T("الكميات لازم تكون أرقام موجبة (لحد 3 أرقام عشرية)."),
        Application.Inventory.BranchInventoryRowIssue.WastageReasonRequired => UiText.T("سبب الهالك مطلوب لما يكون فيه هالك."),
        Application.Inventory.BranchInventoryRowIssue.TransferTargetRequired => UiText.T("اختار الفرع المستلم للتحويل."),
        Application.Inventory.BranchInventoryRowIssue.TransferToOwnBranch => UiText.T("مينفعش تحوّل لنفس الفرع."),
        Application.Inventory.BranchInventoryRowIssue.TransferTargetWithoutQuantity => UiText.T("فيه فرع مستلم من غير كمية تحويل."),
        Application.Inventory.BranchInventoryRowIssue.NegativeClosingNotConfirmed => UiText.T("الرصيد الختامي بالسالب — علّم «تأكيد»."),
        _ => UiText.T("الرصيد الختامي بالسالب — لازم تسجّل الجرد الفعلي.")
    };

    public static string DayStatus(BranchInventoryDayStatus s) => s == BranchInventoryDayStatus.Closed ? UiText.T("متقفل") : UiText.T("مفتوح");

    public static string DayStatusTone(BranchInventoryDayStatus s) => s == BranchInventoryDayStatus.Closed ? "inv-tone-success" : "inv-tone-warning";

    public static string TransferStatusAr(StockTransferStatus s) => s switch
    {
        StockTransferStatus.Received => "تم الاستلام",
        StockTransferStatus.ReceivedWithDifferences => "استلام بفروقات",
        StockTransferStatus.Cancelled => "مسحوب",
        _ => "في الطريق"
    };

    public static string TransferStatus(StockTransferStatus s) => UiText.T(TransferStatusAr(s));

    public static string TransferStatusTone(StockTransferStatus s) => s switch
    {
        StockTransferStatus.Received => "inv-tone-success",
        StockTransferStatus.ReceivedWithDifferences => "inv-tone-danger",
        StockTransferStatus.Cancelled => "inv-tone-muted",
        _ => "inv-tone-info"
    };

    /// <summary>A signed quantity for the variance column («+2», «−1.5», «0»).</summary>
    public static string SignedQty(decimal q) => q > 0 ? "+" + Qty(q) : q < 0 ? "−" + Qty(-q) : "0";

    /// <summary>«نوفمبر 2026».</summary>
    public static string Month(DateOnly firstOfMonth) => firstOfMonth.ToString("MMMM yyyy", Models.QmDashboardFormat.DisplayCulture);

    public static string ItemName(InventoryItem item) => UiLanguage.Pick(item.Name, item.NameEn);
    public static string SectionName(ItemSection section) => UiLanguage.Pick(section.Name, section.NameEn);
    public static string LocationName(StockLocation location) => UiLanguage.Pick(location.Name, location.NameEn);
}
