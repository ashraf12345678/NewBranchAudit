namespace BranchAudit.Domain.Enums;

// 2026-10-21: Sales («المبيعات»), phase 1. All stored as strings; the zero value is the default (rule 5) and new
// values are only ever appended (the names are what the database holds).

/// <summary>A branch day. Draft = shifts still being logged / waiting for the branch manager; Approved = locked until a QM unlocks it.</summary>
public enum SalesEntryStatus
{
    Draft = 0,
    Approved = 1
}

/// <summary>Where the numbers came from (the Excel upload only pre-fills the form; the user still saves).</summary>
public enum SalesEntrySource
{
    Manual = 0,
    Excel = 1,
    /// <summary>2026-12-01: a POS-managed shift («نقطة البيع») — its channel / app / payment lines are DERIVED from the
    /// shift's paid POS orders (Services/Pos/PosShiftTotals) when the cashier closes it on the POS; never typed.</summary>
    Pos = 2
}

/// <summary>Fixed sales channels. DeliveryApps = the sum of the day's app lines (never typed).</summary>
public enum SalesChannel
{
    DineIn = 0,         // صالة
    Takeaway = 1,       // تيك أواي
    DirectDelivery = 2, // ديليفري مباشر
    DeliveryApps = 3    // تطبيقات التوصيل
}

/// <summary>Fixed payment methods. ViaApp = the sum of the day's app lines (never typed).</summary>
public enum SalesPaymentMethod
{
    Cash = 0,     // نقدي
    Card = 1,     // فيزا
    InstaPay = 2, // إنستا باي
    Wallet = 3,   // محفظة (فودافون كاش…)
    ViaApp = 4    // عبر التطبيق
}

/// <summary>2026-10-24: one cashier shift of a day. Open = the cashier's draft (or returned by the branch manager); Closed = «تقفيل الشيفت».</summary>
public enum SalesShiftStatus
{
    Open = 0,
    Closed = 1
}

/// <summary>Cashier shifts.</summary>
public enum SalesShift
{
    Morning = 0, // صباحي
    Evening = 1, // مسائي
    Night = 2    // ليلي
}

/// <summary>A delivery app's settlement cycle — a label only (settlement tracking is out of scope in phase 1).</summary>
public enum SalesSettlementCycle
{
    Weekly = 0,   // أسبوعي
    BiWeekly = 1, // كل أسبوعين
    Monthly = 2   // شهري
}
