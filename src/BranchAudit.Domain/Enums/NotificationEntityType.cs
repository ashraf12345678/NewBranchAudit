namespace BranchAudit.Domain.Enums;

/// <summary>
/// What a Notification points at (2026-09-26). Notification.RelatedEntityId is a polymorphic
/// reference (not a FK) — this says which table it refers to. Stored as a string, same as every
/// other enum in this app.
/// </summary>
public enum NotificationEntityType
{
    Ticket = 0,
    Task = 1,
    Visit = 2,

    /// <summary>2026-10-02: Employee Assessments — RelatedEntityId = AssessmentAssignment.Id.
    /// Added at the end on purpose (values are stored as strings, but don't reorder anyway).</summary>
    AssessmentAssignment = 3,

    /// <summary>2026-10-06: maintenance module — RelatedEntityId = WorkOrder.Id (WorkOrders/Details).</summary>
    WorkOrder = 4,

    /// <summary>
    /// 2026-10-06 (maintenance phase 5): «تقرير الأسبوع / الشهر جاهز». RelatedEntityId encodes the period (not a FK):
    /// kind × 100000000 + yyyyMMdd of the period start, kind 1 = week, 2 = month (MaintenanceReportPeriodCode).
    /// Also the "once per user per period" key — no extra table.
    /// </summary>
    MaintenanceReport = 5,

    /// <summary>2026-10-09: «زيارة مجمّعة» — RelatedEntityId = VisitGroup.Id (VisitGroups/Details).</summary>
    VisitGroup = 6,

    /// <summary>2026-10-10 (positions plan, phase 4): an escalated missed visit, for a manager — opens the admin
    /// «تفاصيل الزيارة» (Visits/Info) instead of the supervisor's own Visits/Details. RelatedEntityId = Visit.Id.</summary>
    VisitInfo = 7,

    /// <summary>2026-11-22: Inventory — a branch order («طلب بضاعة»). RelatedEntityId = StockRequest.Id
    /// (StockRequests/Open picks the inbox / receipt / details page the reader may open).</summary>
    StockRequest = 8,

    /// <summary>2026-11-28: Inventory phase 2 — a transfer between branches («تحويل»). RelatedEntityId = StockTransfer.Id
    /// (StockTransfers/Open picks the receipt page or the details page the reader may open).</summary>
    StockTransfer = 9
}
