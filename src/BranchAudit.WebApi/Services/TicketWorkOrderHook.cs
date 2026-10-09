using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-08: the Application-layer face of <see cref="IWorkOrderService.AttachIfMaintenanceAsync"/> — the one
/// work-order hook, shared by Tickets/Create and the audit-generated tickets (SubmitAuditCommandHandler).
/// The current request's user is the actor whose role goes on the stage-1 log row.
/// </summary>
public class TicketWorkOrderHook : ITicketWorkOrderHook
{
    private readonly IWorkOrderService _workOrders;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public TicketWorkOrderHook(IWorkOrderService workOrders, IHttpContextAccessor httpContextAccessor)
    {
        _workOrders = workOrders;
        _httpContextAccessor = httpContextAccessor;
    }

    public Task AttachIfMaintenanceAsync(Ticket ticket, Department? department, string actorUserId) =>
        _workOrders.AttachIfMaintenanceAsync(ticket, department, actorUserId,
            _httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal());
}
