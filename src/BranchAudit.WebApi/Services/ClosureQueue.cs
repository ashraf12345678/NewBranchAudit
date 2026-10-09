using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-07: the tickets waiting for a QualityManager / OperationsManager close-or-reopen decision — moved out of
/// QualityDashboardService so the QM card and «صندوق القرارات» («إغلاق» tab) use one rule:
/// Resolved, and when the ticket has a work order, that work order is at stage 8 (the branch confirmed receipt).
/// A work-order ticket is Resolved at stage 7 too, but is not a decision yet. Branch scoping is the caller's job.
/// </summary>
public static class ClosureQueue
{
    public static IQueryable<Ticket> AwaitingClosure(IApplicationDbContext context) =>
        context.Tickets.Where(t => t.Status == TicketStatus.Resolved
            && !context.WorkOrders.Any(w => w.TicketId == t.Id && w.Stage != WorkOrderStage.Closure));
}
