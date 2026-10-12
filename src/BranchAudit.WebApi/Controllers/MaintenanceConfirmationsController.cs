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
/// Policies.ConfirmMaintenanceWork, AND on every request (2026-10-10, phase 5): the ticket's branch is in the caller's
/// «فروعه» set (UserBranch ∪ ManagedBranchId) — several people may act for one branch, the first one wins (ClaimAsync).
/// Was: the caller manages the ticket's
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
    private readonly IHierarchyResolver _hierarchy;

    public MaintenanceConfirmationsController(IApplicationDbContext context, IWorkOrderService workOrders,
        IBranchAccessService branchAccess, UserManager<ApplicationUser> userManager, IHierarchyResolver hierarchy)
    {
        _context = context;
        _workOrders = workOrders;
        _branchAccess = branchAccess;
        _userManager = userManager;
        _hierarchy = hierarchy;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(int workOrderId)
    {
        var (workOrder, error) = await LoadAsync(workOrderId);
        if (workOrder is null)
            return error!;

        await using var tx = await Db.Database.BeginTransactionAsync();
        if (!await ClaimAsync(workOrder.Id, WorkOrderStage.Closure)) // 2026-10-10: first one wins
        {
            await tx.RollbackAsync();
            TempData["ToastError"] = await RefusalAsync(workOrder.Id);
            return RedirectToTicket(workOrder.TicketId);
        }

        var now = DateTime.UtcNow;
        workOrder.BranchConfirmedAt = now;
        workOrder.BranchConfirmedById = CurrentUserId;
        _workOrders.Move(workOrder, WorkOrderStage.Closure, CurrentUserId, WorkOrderService.ActorRole(User),
            "تم الاستلام من الفرع", syncTicketStatus: false); // stored → Arabic
        await _context.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync();

        await _workOrders.NotifyRoutedAsync(workOrder,
            $"الفرع أكد استلام أعمال الصيانة — أمر عمل #{workOrder.TicketId} بانتظار الإغلاق.", Policies.ValidateTickets); // 2026-10-10: routed up the hierarchy // 2026-10-09: the closers (was QM + Ops roles)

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

        await using var tx = await Db.Database.BeginTransactionAsync();
        if (!await ClaimAsync(workOrder.Id, WorkOrderStage.Execution)) // 2026-10-10: first one wins
        {
            await tx.RollbackAsync();
            TempData["ToastError"] = await RefusalAsync(workOrder.Id);
            return RedirectToTicket(workOrder.TicketId);
        }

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
        await tx.CommitAsync();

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

        // 2026-10-10 (positions plan, phase 5): any ConfirmMaintenanceWork holder whose «فروعه» contains the branch
        // (was: the user whose ManagedBranchId is the branch).
        var user = await _userManager.GetUserAsync(User);
        if (user is null || !(await _hierarchy.ActorBranchIdsAsync(user, Policies.ConfirmMaintenanceWork)).Contains(workOrder.Ticket.BranchId))
            return (null, Forbid());

        if (workOrder.Stage != WorkOrderStage.BranchConfirmation)
        {
            TempData["ToastError"] = await RefusalAsync(workOrder.Id);
            return (null, RedirectToTicket(workOrder.TicketId));
        }

        return (workOrder, null);
    }

    private DbContext Db => (DbContext)_context;

    /// <summary>
    /// 2026-10-10 (phase 5) double-action guard — several people may act for the same branch, the first one wins.
    /// Stage 7 → <paramref name="to"/> only if it is STILL stage 7 in the database (same pattern as quotation approval);
    /// run inside the caller's transaction so the row stays locked until the decision is saved.
    /// </summary>
    private async Task<bool> ClaimAsync(int workOrderId, WorkOrderStage to) =>
        await _context.WorkOrders
            .Where(w => w.Id == workOrderId && w.Stage == WorkOrderStage.BranchConfirmation)
            .ExecuteUpdateAsync(s => s.SetProperty(w => w.Stage, to)) == 1;

    /// <summary>Why the stage-7 action was refused: already confirmed/rejected by someone (who), or simply not waiting.</summary>
    private async Task<string> RefusalAsync(int workOrderId)
    {
        var w = await _context.WorkOrders.AsNoTracking().Where(x => x.Id == workOrderId)
            .Select(x => new { x.BranchConfirmedById, x.BranchConfirmedAt, x.BranchRejectedById, x.BranchRejectedAt }).FirstOrDefaultAsync();
        var confirmed = w?.BranchConfirmedAt is not null && (w.BranchRejectedAt is null || w.BranchConfirmedAt > w.BranchRejectedAt);
        var byId = confirmed ? w!.BranchConfirmedById : w?.BranchRejectedById;
        var byName = byId is null ? null : (await _userManager.FindByIdAsync(byId))?.FullName;
        if (byName is null)
            return UiText.T("أمر العمل ده مش بانتظار تأكيد الاستلام.");
        return confirmed
            ? UiText.T("تم اتخاذ القرار بالفعل — أكّد الاستلام: {0}. مفيش إجراء مطلوب منك.", byName)
            : UiText.T("تم اتخاذ القرار بالفعل — رفض الاستلام: {0}. مفيش إجراء مطلوب منك.", byName);
    }

    private IActionResult RedirectToTicket(int ticketId) =>
        RedirectToAction("Details", "Tickets", new { ticketId });
}
