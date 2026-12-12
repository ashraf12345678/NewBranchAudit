using BranchAudit.Application.Tasks;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-09-29 (sidebar redesign, docs/design/qm-dashboard): what the sidebar in _Layout needs on
/// every signed-in page — the user card (name, initials, role) and the two nav badges.
///
/// - OpenTickets: open tickets (not Closed/Rejected) the caller can see — BranchAccessService's
///   branches (all for the full-access roles), active branches only, which is the same number as
///   the QualityManager dashboard's "التذاكر المفتوحة" KPI. Null when the caller doesn't pass
///   Policies.ViewTickets (no التذاكر link at all then).
/// - MyWork: the "مهامي" count. 2026-10-12: open task copies only (WorkTaskQueries.OpenTasks) — was IMyWorkService.CountAsync.
/// </summary>
public interface ISidebarDataService
{
    Task<SidebarData?> GetAsync(ClaimsPrincipal principal);
}

public class SidebarData
{
    public string FullName { get; set; } = string.Empty;
    public string Initials { get; set; } = string.Empty;
    public string RoleLabel { get; set; } = string.Empty;
    public int? OpenTickets { get; set; }
    public int MyWork { get; set; }

    /// <summary>2026-10-02 (v2): attempts awaiting manual grading (ManageAssessments only) — the «النتائج» chip.</summary>
    public int? AssessmentGradingQueue { get; set; }

    /// <summary>2026-10-06: nominated quotations + pending invoices waiting for approval (ApproveMaintenanceSpend: Ops or, since 2026-10-07, QM) — the «اعتماد الصيانة» chip.</summary>
    public int? PendingMaintenanceApprovals { get; set; }

    /// <summary>2026-11-22: branch orders waiting for the warehouse (Submitted) — FulfillStockRequests holders.</summary>
    public int? NewStockRequests { get; set; }

    /// <summary>2026-11-22: shipped orders of the user's ConfirmStockReceipt branches, waiting for «تأكيد الاستلام».</summary>
    public int? StockAwaitingReceipt { get; set; }

    /// <summary>2026-11-28: past «جرد اليوم» days still open in the user's EnterBranchInventory branches.</summary>
    public int? OpenInventoryDays { get; set; }

    /// <summary>2026-11-28: transfers sent to the user's ConfirmStockTransfer branches, waiting for «تأكيد الاستلام».</summary>
    public int? IncomingTransfers { get; set; }
}

public class SidebarDataService : ISidebarDataService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationService _authorization;
    private readonly IBranchAccessService _branchAccess;
    private readonly IMaintenanceReportNotifier _reportNotifier;
    private readonly ILogger<SidebarDataService> _logger;
    private readonly IEscalationService _escalations;
    private readonly IOrgScopeService _scope;
    private readonly BranchAudit.Application.Sales.SalesOptions _salesOptions;

    public SidebarDataService(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        IAuthorizationService authorization, IBranchAccessService branchAccess,
        IMaintenanceReportNotifier reportNotifier, ILogger<SidebarDataService> logger, IEscalationService escalations, IOrgScopeService scope,
        Microsoft.Extensions.Options.IOptions<BranchAudit.Application.Sales.SalesOptions> salesOptions)
    {
        _salesOptions = salesOptions.Value;
        _context = context;
        _userManager = userManager;
        _authorization = authorization;
        _branchAccess = branchAccess;
        _reportNotifier = reportNotifier;
        _logger = logger;
        _escalations = escalations;
        _scope = scope;
    }

    public async Task<SidebarData?> GetAsync(ClaimsPrincipal principal)
    {
        var user = await _userManager.GetUserAsync(principal);
        if (user is null)
            return null;

        var data = new SidebarData
        {
            FullName = string.IsNullOrWhiteSpace(user.FullName) ? user.Email ?? string.Empty : user.FullName,
            // 2026-10-09 (positions plan, phase 2): the position name (was a label per role).
            RoleLabel = await PositionLabels.ForUserAsync(_context, _userManager, user) ?? string.Empty,
            // 2026-10-12 (Trello board): the «المهام» badge = my open task copies only (Pending + InProgress, not
            // archived). Tickets have their own badge; visits/exams show on the board strip and in the list view.
            MyWork = await _context.WorkTasks.Where(t => t.AssignedToUserId == user.Id).OpenTasks().CountAsync()
        };
        data.Initials = Initials(data.FullName);

        // 2026-10-10 (positions plan, phase 4): escalation of overdue work — lazy, throttled, before the bell renders.
        await _escalations.RunIfDueAsync();

        if ((await _authorization.AuthorizeAsync(principal, Policies.ViewTickets)).Succeeded)
        {
            var open = _context.Tickets.Where(t => t.Branch.IsActive
                && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);
            // 2026-10-10 (phase 4): the same rows Tickets/Index lists — the ViewTickets scope, plus (2026-10-06) the
            // tickets routed to the department the user manages.
            var spec = await _scope.ScopeAsync(principal, Policies.ViewTickets);
            var managedDepartmentId = user.ManagedDepartmentId;
            if (!spec.IsAll)
            {
                var branchIds = spec.BranchIds;
                var userIds = spec.UserIds;
                var scopeDepartmentId = spec.DepartmentId;
                open = open.Where(t => branchIds.Contains(t.BranchId)
                    || (managedDepartmentId != null && t.AssignedToDepartmentId == managedDepartmentId)
                    || (scopeDepartmentId != null && t.AssignedToDepartmentId == scopeDepartmentId)
                    || userIds.Contains(t.CreatedById));
            }
            data.OpenTickets = await open.CountAsync();
        }

        if ((await _authorization.AuthorizeAsync(principal, Policies.ManageAssessments)).Succeeded)
            data.AssessmentGradingQueue = await _context.AssessmentAttempts.CountAsync(t =>
                t.Status == BranchAudit.Domain.Enums.AssessmentAttemptStatus.AwaitingGrading && t.Assignment.CancelledAt == null);

        // 2026-10-06 (maintenance phase 5): first visit after a new week/month → «تقرير … جاهز» (once per user per
        // period). Runs before the bell renders (the layout reads this first). Never allowed to break a page.
        if ((await _authorization.AuthorizeAsync(principal, Policies.ViewMaintenance)).Succeeded)
        {
            try { await _reportNotifier.EnsureAsync(user.Id); }
            catch (Exception ex) { _logger.LogError(ex, "Maintenance report notification check failed"); }
        }

        // OperationsManager / QualityManager have full branch access, so no scope filter is needed for this count.
        if ((await _authorization.AuthorizeAsync(principal, Policies.ApproveMaintenanceSpend)).Succeeded)
            data.PendingMaintenanceApprovals = await _context.Quotations.CountAsync(q =>
                q.Status == QuotationStatus.Nominated && q.WorkOrder.Stage == WorkOrderStage.QuoteApproval)
                // 2026-10-06 (phase 2): + maintenance invoices waiting for approval.
                + await _context.Invoices.CountAsync(i => i.Status == InvoiceStatus.PendingApproval && i.WorkOrderId != null);

        // 2026-11-22: Inventory badges — the same rows StockInbox / StockRequests list (StockRequestQueries).
        if ((await _authorization.AuthorizeAsync(principal, Policies.FulfillStockRequests)).Succeeded)
            data.NewStockRequests = await _context.StockRequests.CountAsync(r => r.Status == StockRequestStatus.Submitted);
        if ((await _authorization.AuthorizeAsync(principal, Policies.ConfirmStockReceipt)).Succeeded)
            data.StockAwaitingReceipt = await StockRequestQueries
                .InScope(_context.StockRequests, await _scope.ScopeAsync(principal, Policies.ConfirmStockReceipt))
                .CountAsync(r => r.Status == StockRequestStatus.Shipped);

        // 2026-11-28: phase 2 badges — open past days (BranchInventoryQueries, the Sales business day) and incoming transfers.
        if ((await _authorization.AuthorizeAsync(principal, Policies.EnterBranchInventory)).Succeeded)
        {
            var spec = await _scope.ScopeAsync(principal, Policies.EnterBranchInventory);
            var ids = spec.IsAll ? new List<int>() : spec.BranchIds.ToList(); // «الكل» = a head-office role: no per-branch badge
            var today = BranchAudit.Application.Sales.SalesBusinessDay.For(BranchAudit.Domain.Common.AppClock.Now, _salesOptions.NightShiftCutoffHour);
            var open = 0;
            foreach (var id in ids.Take(20))
                open += (await BranchInventoryQueries.OpenDaysBeforeAsync(_context, id, today, default)).Count;
            data.OpenInventoryDays = open;
        }
        if ((await _authorization.AuthorizeAsync(principal, Policies.ConfirmStockTransfer)).Succeeded)
        {
            var spec = await _scope.ScopeAsync(principal, Policies.ConfirmStockTransfer);
            var ids = spec.BranchIds;
            data.IncomingTransfers = await _context.StockTransfers.CountAsync(t => t.Status == StockTransferStatus.Sent
                && (spec.IsAll || ids.Contains(t.ToBranchId)));
        }

        return data;
    }

    // "أحمد الشافعي" → "أش" (first letter of the first two words), "Quality Manager" → "QM".
    private static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => (parts[0][..1] + parts[1][..1]).ToUpperInvariant()
        };
    }

}
