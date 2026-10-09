using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-06: Maintenance module, phase 2 — stage 7 «تأكيد استلام الفرع». POSTs only; the UI is on
/// Tickets/Details (+ a highlighted row on Tickets/Index), because the BranchManager has no ViewMaintenance.
///
/// Policies.ConfirmMaintenanceWork = BranchManager only, AND on every request: the caller manages the ticket's
/// branch (ManagedBranchId) and IBranchAccessService allows that branch, AND the work order is at stage 7.
/// The MaintenanceManager can never reach this (policy), even with a forged POST.
///
/// Confirm → stage 8 (Closure; ticket stays Resolved) + QualityManager/OperationsManager notified.
/// Reject (reason mandatory) → stage 5 (Execution), ticket Reopened, maintenance handler notified.
/// </summary>
[Authorize(Policy = Policies.ConfirmMaintenanceWork)]
public class MaintenanceConfirmationsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IBranchAccessService _branchAccess;
    private readonly UserManager<ApplicationUser> _userManager;

    public MaintenanceConfirmationsController(IApplicationDbContext context, IWorkOrderService workOrders,
        IBranchAccessService branchAccess, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _workOrders = workOrders;
        _branchAccess = branchAccess;
        _userManager = userManager;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int workOrderId)
    {
        var (workOrder, error) = await LoadAsync(workOrderId);
        if (workOrder is null)
            return error!;

        var now = DateTime.UtcNow;
        workOrder.BranchConfirmedAt = now;
        workOrder.BranchConfirmedById = CurrentUserId;
        _workOrders.Move(workOrder, WorkOrderStage.Closure, CurrentUserId, WorkOrderService.ActorRole(User),
            "تم الاستلام من الفرع", syncTicketStatus: false); // stored → Arabic
        await _context.SaveChangesAsync(CancellationToken.None);

        await _workOrders.NotifyRolesAsync(workOrder,
            $"الفرع أكد استلام أعمال الصيانة — أمر عمل #{workOrder.TicketId} بانتظار الإغلاق.",
            UserRole.QualityManager, UserRole.OperationsManager);

        TempData["ToastSuccess"] = UiText.T("تم تأكيد الاستلام — التذكرة بانتظار الإغلاق من الجودة أو التشغيل.");
        return RedirectToTicket(workOrder.TicketId);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int workOrderId, string? reason)
    {
        var (workOrder, error) = await LoadAsync(workOrderId);
        if (workOrder is null)
            return error!;

        if (string.IsNullOrWhiteSpace(reason))
        {
            TempData["ToastError"] = UiText.T("لازم تكتب سبب رفض الاستلام.");
            return RedirectToTicket(workOrder.TicketId);
        }

        var trimmed = reason.Trim().Length > 1000 ? reason.Trim()[..1000] : reason.Trim();
        var now = DateTime.UtcNow;
        var role = WorkOrderService.ActorRole(User);

        workOrder.BranchRejectedAt = now;
        workOrder.BranchRejectedById = CurrentUserId;
        workOrder.BranchRejectionReason = trimmed;
        workOrder.BranchConfirmedAt = null;
        workOrder.BranchConfirmedById = null;
        workOrder.ExecutionCompletedAt = null;
        _workOrders.Move(workOrder, WorkOrderStage.Execution, CurrentUserId, role, trimmed, syncTicketStatus: false);
        _workOrders.SetTicketStatus(workOrder.Ticket, TicketStatus.Reopened, CurrentUserId, trimmed);
        await _context.SaveChangesAsync(CancellationToken.None);

        await _workOrders.NotifyMaintenanceHandlersAsync(workOrder,
            $"الفرع رفض استلام أعمال الصيانة — أمر عمل #{workOrder.TicketId}: {trimmed}", CurrentUserId);

        TempData["ToastSuccess"] = UiText.T("تم رفض الاستلام — رجع أمر العمل للصيانة للتنفيذ.");
        return RedirectToTicket(workOrder.TicketId);
    }

    /// <summary>The work order, only if: stage 7, the caller manages its ticket's branch, and branch access allows it.</summary>
    private async Task<(WorkOrder? WorkOrder, IActionResult? Error)> LoadAsync(int workOrderId)
    {
        var workOrder = await _context.WorkOrders
            .Include(w => w.Ticket)
            .FirstOrDefaultAsync(w => w.Id == workOrderId);
        if (workOrder is null)
            return (null, NotFound());

        var user = await _userManager.GetUserAsync(User);
        if (user is null || user.ManagedBranchId != workOrder.Ticket.BranchId
            || !await _branchAccess.CanAccessBranchAsync(workOrder.Ticket.BranchId))
            return (null, Forbid());

        if (workOrder.Stage != WorkOrderStage.BranchConfirmation)
        {
            TempData["ToastError"] = UiText.T("أمر العمل ده مش بانتظار تأكيد الاستلام.");
            return (null, RedirectToTicket(workOrder.TicketId));
        }

        return (workOrder, null);
    }

    private IActionResult RedirectToTicket(int ticketId) =>
        RedirectToAction("Details", "Tickets", new { ticketId });
}
