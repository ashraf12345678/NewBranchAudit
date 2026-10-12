using BranchAudit.WebApi.Authorization;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-06 (maintenance phase 1): the single place for work-order creation, stage transitions,
/// the stage → ticket-status mapping, data scope and work-order notifications.
///
/// Stage → Ticket.Status (plan 2.1): stage 1 = Open; from stage 2 (Assessment) on = InProgress
/// (+ a TicketStatusLog row). Stages 6–8 (Resolved/Closed) come with phase 2.
///
/// None of the methods save — callers add their own changes and call SaveChangesAsync once, so a
/// transition and its logs are one transaction.
/// </summary>
public interface IWorkOrderService
{
    /// <summary>
    /// Adds a stage-1 work order (+ its creation log) for a ticket that is being routed to
    /// <paramref name="department"/>, when that department is a maintenance department. Does nothing
    /// (returns null) otherwise, so non-maintenance routing is unchanged. The ticket may be unsaved.
    /// </summary>
    Task<WorkOrder?> AttachIfMaintenanceAsync(Ticket ticket, Department? department, string actorUserId, ClaimsPrincipal actor);

    /// <summary>
    /// 2026-10-07: tickets that should have a work order and don't — routed to a department flagged
    /// IsMaintenance, status Open / InProgress / Reopened (never Resolved, Closed or Rejected), and no
    /// WorkOrders row. Used by «إنشاء أوامر العمل الناقصة» (preview and confirm use the same query).
    /// </summary>
    IQueryable<Ticket> BackfillCandidates();

    /// <summary>
    /// 2026-10-07: adds a stage-1 work order for an EXISTING ticket (from <see cref="BackfillCandidates"/>),
    /// marked IsBackfilled, SLA counted from now, with a log note. The ticket's status is left as it is.
    /// </summary>
    Task<WorkOrder> AttachBackfilledAsync(Ticket ticket, string actorUserId, ClaimsPrincipal actor);

    /// <summary>
    /// Work orders the current user may see: every one for the full-access roles (QualityManager,
    /// OperationsManager, CEO — BranchAccessService), otherwise only those on tickets routed to the
    /// department the user manages (the MaintenanceManager) or on branches in the user's scope.
    /// </summary>
    Task<IQueryable<WorkOrder>> ScopedAsync();

    /// <summary>Moves <paramref name="workOrder"/> to <paramref name="to"/> and logs it. The work order's Ticket must be loaded.</summary>
    /// <param name="syncTicketStatus">
    /// false = leave Ticket.Status alone (phase 2 back-moves: branch rejection / reopen set Reopened
    /// themselves, closing is done by TicketsController.Approve).
    /// </param>
    void Move(WorkOrder workOrder, WorkOrderStage to, string actorUserId, string actorRole, string? notes = null, bool syncTicketStatus = true);

    /// <summary>Sets the ticket's status and writes its TicketStatusLog row (phase 2: Resolved at «إرسال للفرع», Reopened on a branch rejection).</summary>
    void SetTicketStatus(Ticket ticket, TicketStatus status, string actorUserId, string? notes);

    /// <summary>Stage 7's possible actors: ConfirmMaintenanceWork holders whose «فروعه» contain the branch (2026-10-10).</summary>
    Task<List<string>> ActiveBranchManagerIdsAsync(int branchId);

    /// <summary>Branches that have at least one active BranchManager (for the "no branch manager" warnings).</summary>
    Task<HashSet<int>> BranchIdsWithActiveManagerAsync();

    /// <summary>Notifies every active holder of any of the given permission keys about a work order (WorkOrders/Details
    /// link). 2026-10-09 (positions plan, phase 2): was "every user in the given roles".</summary>
    Task NotifyHoldersAsync(WorkOrder workOrder, string message, params string[] permissionKeys);

    /// <summary>Notifies the branch's active BranchManager(s). Links to the TICKET (they have no ViewMaintenance).</summary>
    Task NotifyBranchManagersAsync(WorkOrder workOrder, string message);

    /// <summary>2026-10-10 (phases 4 + 6): notifies the approver(s) the hierarchy routes <paramref name="approvingKey"/> to.</summary>
    Task NotifyRoutedAsync(WorkOrder workOrder, string message, string approvingKey);

    /// <summary>Logs an event that doesn't change the stage (start of execution, waiting-for-parts toggle).</summary>
    void LogInStage(WorkOrder workOrder, string actorUserId, string actorRole, string notes);

    /// <summary>
    /// Notifies every active approver (a quotation/invoice waits for approval). 2026-10-07: OperationsManager AND
    /// QualityManager — either one may decide (Policies.ApproveMaintenanceSpend).
    /// </summary>
    Task NotifyApproversAsync(WorkOrder workOrder, string message);

    /// <summary>
    /// 2026-10-07: the latest approve/reject decision per quotation/invoice id, from MaintenanceApprovalLog (the
    /// only place the decider's role is stored) — «اعتمده: {name} · {role}» and the double-action refusal message.
    /// </summary>
    Task<Dictionary<int, MaintenanceDecision>> GetDecisionsAsync(MaintenanceApprovalEntity entity, IReadOnlyCollection<int> ids);

    /// <summary>Notifies the work order's maintenance handler(s): the manager of the ticket's department.</summary>
    Task NotifyMaintenanceHandlersAsync(WorkOrder workOrder, string message, string? excludeUserId = null);
}

public class WorkOrderService : IWorkOrderService
{
    private readonly IApplicationDbContext _context;
    private readonly IMaintenanceSettingsService _settings;
    private readonly IBranchAccessService _branchAccess;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ITicketHandlerService _ticketHandlers;
    private readonly INotificationService _notifications;
    private readonly IPermissionService _permissions;
    private readonly IHierarchyResolver _hierarchy;

    public WorkOrderService(IApplicationDbContext context, IMaintenanceSettingsService settings,
        IBranchAccessService branchAccess, UserManager<ApplicationUser> userManager,
        IHttpContextAccessor httpContextAccessor, ITicketHandlerService ticketHandlers,
        INotificationService notifications, IPermissionService permissions, IHierarchyResolver hierarchy)
    {
        _context = context;
        _settings = settings;
        _branchAccess = branchAccess;
        _userManager = userManager;
        _httpContextAccessor = httpContextAccessor;
        _ticketHandlers = ticketHandlers;
        _notifications = notifications;
        _permissions = permissions;
        _hierarchy = hierarchy;
    }

    /// <summary>
    /// The role a log row records for <paramref name="user"/> — the most specific role first, so an
    /// account with several roles is logged by the one that matters for maintenance.
    /// </summary>
    public static string ActorRole(ClaimsPrincipal user)
    {
        foreach (var role in new[]
                 {
                     UserRole.OperationsManager, UserRole.MaintenanceManager, UserRole.QualityManager,
                     UserRole.BranchManager, UserRole.CEO, UserRole.Supervisor, UserRole.SystemAdmin
                 })
        {
            if (user.IsInRole(role.ToString()))
                return role.ToString();
        }
        return string.Empty;
    }

    /// <summary>Initial priority from the ticket's severity (plan 5.2): High → High, Medium → Normal, Low → Low. Urgent is only ever set by hand.</summary>
    public static WorkOrderPriority PriorityFromSeverity(SeverityLevel severity) => severity switch
    {
        SeverityLevel.High => WorkOrderPriority.High,
        SeverityLevel.Low => WorkOrderPriority.Low,
        _ => WorkOrderPriority.Normal
    };

    public async Task<WorkOrder?> AttachIfMaintenanceAsync(Ticket ticket, Department? department, string actorUserId, ClaimsPrincipal actor)
    {
        if (department is null || !department.IsMaintenance)
            return null;

        return await AddStageOneAsync(ticket, actorUserId, actor, backfilled: false);
    }

    /// <summary>The ticket statuses a backfill may pick up (decision 2026-10-07).</summary>
    private static readonly TicketStatus[] BackfillStatuses = { TicketStatus.Open, TicketStatus.InProgress, TicketStatus.Reopened };

    public IQueryable<Ticket> BackfillCandidates() =>
        _context.Tickets
            .Where(t => t.AssignedToDepartment != null && t.AssignedToDepartment.IsMaintenance)
            .Where(t => BackfillStatuses.Contains(t.Status))
            .Where(t => !_context.WorkOrders.Any(w => w.TicketId == t.Id));

    public Task<WorkOrder> AttachBackfilledAsync(Ticket ticket, string actorUserId, ClaimsPrincipal actor) =>
        AddStageOneAsync(ticket, actorUserId, actor, backfilled: true);

    private async Task<WorkOrder> AddStageOneAsync(Ticket ticket, string actorUserId, ClaimsPrincipal actor, bool backfilled)
    {
        var settings = await _settings.GetAsync();
        var priority = PriorityFromSeverity(ticket.Severity);
        var hours = settings.SlaHoursFor(priority);
        var now = DateTime.UtcNow;

        var description = (ticket.Description ?? string.Empty).Trim();
        var title = description.Length > 200 ? description[..197] + "..." : description;

        var workOrder = new WorkOrder
        {
            Ticket = ticket,
            Title = string.IsNullOrWhiteSpace(title) ? "أمر عمل صيانة" : title, // stored → Arabic (rule 11)
            Priority = priority,
            Stage = WorkOrderStage.TicketReceived,
            // backfilled: the SLA clock starts now, not at the ticket's creation (decision 2026-10-07)
            SlaHours = hours,
            SlaDueAt = now.AddHours(hours),
            IsBackfilled = backfilled,
            CreatedAt = now,
            CreatedBy = actorUserId
        };
        workOrder.StageLogs.Add(new WorkOrderStageLog
        {
            FromStage = null,
            ToStage = WorkOrderStage.TicketReceived,
            ActorUserId = actorUserId,
            ActorRole = ActorRole(actor),
            At = now,
            // stored → Arabic (rule 11)
            Notes = backfilled ? "أمر عمل منشأ لاحقًا لتذكرة موجودة (إنشاء أوامر العمل الناقصة) — الـSLA محسوب من وقت الإنشاء." : null
        });
        _context.WorkOrders.Add(workOrder);
        return workOrder;
    }

    public async Task<IQueryable<WorkOrder>> ScopedAsync()
    {
        var query = _context.WorkOrders.AsQueryable();
        if (await _branchAccess.HasFullBranchAccessAsync())
            return query;

        var principal = _httpContextAccessor.HttpContext?.User;
        var user = principal is null ? null : await _userManager.GetUserAsync(principal);
        var managedDepartmentId = user?.ManagedDepartmentId;
        var branchIds = (await _branchAccess.GetAccessibleBranchIdsAsync()) ?? new HashSet<int>();

        return query.Where(w =>
            (managedDepartmentId != null && w.Ticket.AssignedToDepartmentId == managedDepartmentId)
            || branchIds.Contains(w.Ticket.BranchId));
    }

    public void Move(WorkOrder workOrder, WorkOrderStage to, string actorUserId, string actorRole, string? notes = null, bool syncTicketStatus = true)
    {
        var now = DateTime.UtcNow;
        var from = workOrder.Stage;

        workOrder.Stage = to;
        workOrder.UpdatedAt = now;
        workOrder.UpdatedBy = actorUserId;
        _context.WorkOrderStageLogs.Add(new WorkOrderStageLog
        {
            WorkOrderId = workOrder.Id,
            FromStage = from,
            ToStage = to,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            At = now,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
        });

        // From stage 2 on the ticket is «قيد التنفيذ» (InProgress). Only Open/Reopened move — a
        // ticket that's already InProgress keeps its log quiet.
        var ticket = workOrder.Ticket;
        if (syncTicketStatus && to >= WorkOrderStage.Assessment && to <= WorkOrderStage.Execution
            && ticket.Status is TicketStatus.Open or TicketStatus.Reopened)
        {
            ticket.Status = TicketStatus.InProgress;
            _context.TicketStatusLogs.Add(new TicketStatusLog
            {
                TicketId = ticket.Id,
                Status = TicketStatus.InProgress,
                ChangedById = actorUserId,
                ChangedAt = now,
                Notes = "بدأت الصيانة العمل على أمر العمل" // stored → Arabic (rule 11)
            });
        }
    }

    public void LogInStage(WorkOrder workOrder, string actorUserId, string actorRole, string notes)
    {
        var now = DateTime.UtcNow;
        workOrder.UpdatedAt = now;
        workOrder.UpdatedBy = actorUserId;
        _context.WorkOrderStageLogs.Add(new WorkOrderStageLog
        {
            WorkOrderId = workOrder.Id,
            FromStage = workOrder.Stage,
            ToStage = workOrder.Stage,
            ActorUserId = actorUserId,
            ActorRole = actorRole,
            At = now,
            Notes = notes
        });
    }

    public void SetTicketStatus(Ticket ticket, TicketStatus status, string actorUserId, string? notes)
    {
        ticket.Status = status;
        _context.TicketStatusLogs.Add(new TicketStatusLog
        {
            TicketId = ticket.Id,
            Status = status,
            ChangedById = actorUserId,
            ChangedAt = DateTime.UtcNow,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
        });
    }

    // 2026-10-10 (positions plan, phase 5): stage 7's actors = EVERY ConfirmMaintenanceWork holder whose «فروعه»
    // contains the branch (was ViewBranchHome + ManagedBranchId). The first to confirm/reject wins
    // (MaintenanceConfirmationsController claims the stage).
    public async Task<List<string>> ActiveBranchManagerIdsAsync(int branchId) =>
        (await _hierarchy.BranchActorsAsync(branchId, Policies.ConfirmMaintenanceWork)).Select(u => u.Id).ToList();

    public Task<HashSet<int>> BranchIdsWithActiveManagerAsync() =>
        _hierarchy.BranchesWithActorsAsync(Policies.ConfirmMaintenanceWork);

    /// <summary>
    /// 2026-10-10 (positions plan, phases 4 + 6): approval routing — the nearest holder(s) of <paramref name="approvingKey"/>
    /// ABOVE the requester (the signed-in user) whose scope covers the work order's ticket (branch / department); if
    /// nobody above covers it, the key's holders who cover it. Never all holders blindly (IHierarchyResolver).
    /// </summary>
    public async Task NotifyRoutedAsync(WorkOrder workOrder, string message, string approvingKey)
    {
        var ticket = workOrder.Ticket ?? await _context.Tickets.AsNoTracking().FirstAsync(t => t.Id == workOrder.TicketId);
        var requesterId = _httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var approvers = await _hierarchy.RouteApprovalAsync(
            new OrgItem(ticket.BranchId, ticket.AssignedToDepartmentId, requesterId), requesterId, approvingKey);
        var items = approvers.Select(u => u.Id).Distinct().Select(id => (id, message, workOrder.Id)).ToList();
        if (items.Count > 0)
            await _notifications.NotifyManyAsync(items, NotificationEntityType.WorkOrder);
    }

    public async Task NotifyHoldersAsync(WorkOrder workOrder, string message, params string[] permissionKeys)
    {
        var ids = new HashSet<string>();
        foreach (var key in permissionKeys)
            foreach (var u in await _permissions.UsersHoldingAsync(key))
                if (u.IsActive)
                    ids.Add(u.Id);

        var items = ids.Select(id => (id, message, workOrder.Id)).ToList();
        if (items.Count > 0)
            await _notifications.NotifyManyAsync(items, NotificationEntityType.WorkOrder);
    }

    public async Task NotifyBranchManagersAsync(WorkOrder workOrder, string message)
    {
        var items = (await ActiveBranchManagerIdsAsync(workOrder.Ticket.BranchId))
            .Select(id => (id, message, workOrder.TicketId))
            .ToList();
        if (items.Count > 0)
            await _notifications.NotifyManyAsync(items, NotificationEntityType.Ticket);
    }

    /// <summary>
    /// Variance of a work order's invoices against its approved quotation, in percent (decided 2026-10-06):
    /// (sum of the work order's non-rejected invoice totals − quotation total) ÷ quotation total × 100.
    /// Positive = over the quotation. Above <see cref="VarianceReasonThreshold"/> a reason is mandatory.
    /// </summary>
    public static decimal VariancePercent(decimal quotationTotal, decimal invoicesTotal) =>
        quotationTotal <= 0 ? 0 : Math.Round((invoicesTotal - quotationTotal) / quotationTotal * 100m, 2, MidpointRounding.AwayFromZero);

    public const decimal VarianceReasonThreshold = 10m;

    /// <summary>
    /// Stage 8 money rule (decided 2026-10-06): a «بدون تكلفة» work order closes freely; otherwise it needs at
    /// least one invoice and every one of them Approved or Paid (a Pending or Rejected invoice blocks closing).
    /// </summary>
    public static bool InvoicesAllowClosing(WorkOrder workOrder, IReadOnlyCollection<Invoice> invoices) =>
        InvoicesAllowClosing(workOrder.NoCost, invoices.Select(i => i.Status).ToList());

    /// <summary>2026-10-07: the same rule on projected values (the decision inbox loads statuses, not entities).</summary>
    public static bool InvoicesAllowClosing(bool noCost, IReadOnlyCollection<InvoiceStatus> statuses) =>
        noCost || (statuses.Count > 0 && statuses.All(s => s is InvoiceStatus.Approved or InvoiceStatus.Paid));

    // 2026-10-10 (positions plan, phases 4 + 6): routed up the hierarchy (was every ApproveMaintenanceSpend holder).
    public Task NotifyApproversAsync(WorkOrder workOrder, string message) =>
        NotifyRoutedAsync(workOrder, message, Policies.ApproveMaintenanceSpend);

    public async Task<Dictionary<int, MaintenanceDecision>> GetDecisionsAsync(MaintenanceApprovalEntity entity, IReadOnlyCollection<int> ids)
    {
        if (ids.Count == 0)
            return new Dictionary<int, MaintenanceDecision>();

        var logs = await _context.MaintenanceApprovalLogs.AsNoTracking()
            .Where(l => l.EntityType == entity && ids.Contains(l.EntityId)
                && (l.Action == MaintenanceApprovalAction.Approved || l.Action == MaintenanceApprovalAction.Rejected))
            .Select(l => new { l.EntityId, l.Action, l.ActorUserId, l.ActorRole, l.At, l.Id })
            .ToListAsync();
        var latest = logs.GroupBy(l => l.EntityId)
            .Select(g => g.OrderByDescending(l => l.At).ThenByDescending(l => l.Id).First())
            .ToList();

        var actorIds = latest.Select(l => l.ActorUserId).Distinct().ToList();
        var names = await _userManager.Users
            .Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName);

        return latest.ToDictionary(l => l.EntityId, l => new MaintenanceDecision(
            l.Action,
            names.TryGetValue(l.ActorUserId, out var n) ? n : UiText.T("غير معروف"),
            string.IsNullOrEmpty(l.ActorRole) ? "—" : MaintenanceText.RoleLabel(l.ActorRole),
            l.At));
    }

    /// <summary>
    /// 2026-10-07: the role an approve/reject is logged under. Approvals are QM or Ops only, so the log names the
    /// one that let the caller act — not ActorRole's generic order, which would log a QM+MaintenanceManager account
    /// as the MaintenanceManager.
    /// </summary>
    public static string ApproverRole(ClaimsPrincipal user) =>
        user.IsInRole(nameof(UserRole.OperationsManager)) ? nameof(UserRole.OperationsManager)
        : user.IsInRole(nameof(UserRole.QualityManager)) ? nameof(UserRole.QualityManager)
        : ActorRole(user);

    public async Task NotifyMaintenanceHandlersAsync(WorkOrder workOrder, string message, string? excludeUserId = null)
    {
        var handlerIds = await _ticketHandlers.GetHandlerUserIdsAsync(workOrder.Ticket);
        var items = handlerIds.Where(id => id != excludeUserId)
            .Select(id => (id, message, workOrder.Id))
            .ToList();
        if (items.Count > 0)
            await _notifications.NotifyManyAsync(items, NotificationEntityType.WorkOrder);
    }
}

/// <summary>2026-10-07: who approved/rejected a quotation or invoice (MaintenanceApprovalLog) — RoleLabel is already localized.</summary>
public sealed record MaintenanceDecision(MaintenanceApprovalAction Action, string ActorName, string RoleLabel, DateTime At);
