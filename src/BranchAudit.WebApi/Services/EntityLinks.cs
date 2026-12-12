using BranchAudit.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Where a Ticket / Task / Visit "lives" in the UI (2026-09-26) — one place, shared by the
/// notification bell (NotificationsController.Open) and "مهامي" (TasksController.Index), pointing at
/// the existing pages: Tickets/Details (Handler resolves from there), Tasks/Details, and the
/// supervisor's own Visits/Details.
/// </summary>
public static class EntityLinks
{
    public static string For(IUrlHelper url, NotificationEntityType type, int id) => type switch
    {
        NotificationEntityType.Ticket => url.Action("Details", "Tickets", new { ticketId = id })!,
        NotificationEntityType.Task => url.Action("Details", "Tasks", new { id })!,
        // 2026-10-02: an exam assignment — MyAssessments/Open sends the assignee to the exam / result
        // and a Quality Manager to the exam's results page.
        NotificationEntityType.AssessmentAssignment => url.Action("Open", "MyAssessments", new { id })!,
        // 2026-10-06: maintenance work order.
        NotificationEntityType.WorkOrder => url.Action("Details", "WorkOrders", new { id })!,
        // 2026-10-06 (maintenance phase 5): «تقرير … جاهز» — id = MaintenanceReportPeriod.Code (period kind + start date).
        NotificationEntityType.MaintenanceReport => MaintenanceReportPeriod.Decode(id) is { } p
            ? url.Action("Index", "MaintenanceReports", new { period = p.Kind, from = p.Start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) })!
            : url.Action("Index", "MaintenanceReports")!,
        // 2026-10-09: «زيارة مجمّعة» result (QualityManager).
        NotificationEntityType.VisitGroup => url.Action("Details", "VisitGroups", new { id })!,
        // 2026-10-10 (positions plan, phase 4): an escalated missed visit, for a manager (the admin «تفاصيل الزيارة»).
        NotificationEntityType.VisitInfo => url.Action("Info", "Visits", new { id })!,
        // 2026-11-22: a branch order — StockRequests/Open sends each reader to the page they may open (inbox / receipt / details).
        NotificationEntityType.StockRequest => url.Action("Open", "StockRequests", new { id })!,
        // 2026-11-28: a transfer between branches — StockTransfers/Open (the receipt / details page the reader may open).
        NotificationEntityType.StockTransfer => url.Action("Open", "StockTransfers", new { id })!,
        _ => url.Action("Details", "Visits", new { id })!
    };
}
