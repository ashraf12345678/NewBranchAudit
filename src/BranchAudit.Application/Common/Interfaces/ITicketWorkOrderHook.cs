using BranchAudit.Domain.Entities;

namespace BranchAudit.Application.Common.Interfaces;

/// <summary>
/// 2026-10-08: lets Application-layer code (SubmitAuditCommandHandler) use the SAME work-order hook as
/// Tickets/Create — IWorkOrderService.AttachIfMaintenanceAsync, which lives in WebApi. Implemented in
/// WebApi (TicketWorkOrderHook). Adds the stage-1 work order to the context without saving, so it is
/// part of the caller's single SaveChangesAsync (audits stay all-or-nothing).
/// </summary>
public interface ITicketWorkOrderHook
{
    /// <summary>Does nothing when <paramref name="department"/> is null or not flagged IsMaintenance.</summary>
    Task AttachIfMaintenanceAsync(Ticket ticket, Department? department, string actorUserId);
}
