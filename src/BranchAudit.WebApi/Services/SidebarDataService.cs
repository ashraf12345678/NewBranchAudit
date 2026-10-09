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
/// - MyWork: the "مهامي" count (IMyWorkService.CountAsync — same rules as the inbox itself).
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
}

public class SidebarDataService : ISidebarDataService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationService _authorization;
    private readonly IBranchAccessService _branchAccess;
    private readonly IMyWorkService _myWork;
    private readonly IMaintenanceReportNotifier _reportNotifier;
    private readonly ILogger<SidebarDataService> _logger;

    public SidebarDataService(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        IAuthorizationService authorization, IBranchAccessService branchAccess, IMyWorkService myWork,
        IMaintenanceReportNotifier reportNotifier, ILogger<SidebarDataService> logger)
    {
        _context = context;
        _userManager = userManager;
        _authorization = authorization;
        _branchAccess = branchAccess;
        _myWork = myWork;
        _reportNotifier = reportNotifier;
        _logger = logger;
    }

    public async Task<SidebarData?> GetAsync(ClaimsPrincipal principal)
    {
        var user = await _userManager.GetUserAsync(principal);
        if (user is null)
            return null;

        var data = new SidebarData
        {
            FullName = string.IsNullOrWhiteSpace(user.FullName) ? user.Email ?? string.Empty : user.FullName,
            RoleLabel = RoleLabel(principal),
            MyWork = await _myWork.CountAsync(user)
        };
        data.Initials = Initials(data.FullName);

        if ((await _authorization.AuthorizeAsync(principal, Policies.ViewTickets)).Succeeded)
        {
            var branchIds = await _branchAccess.GetAccessibleBranchIdsAsync();
            var open = _context.Tickets.Where(t => t.Branch.IsActive
                && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);
            // 2026-10-06: + tickets routed to the department the user manages — the same rows
            // Tickets/Index lists (needed for MaintenanceManager, whose branch set is now empty).
            var managedDepartmentId = user.ManagedDepartmentId;
            if (branchIds is not null)
                open = open.Where(t => branchIds.Contains(t.BranchId)
                    || (managedDepartmentId != null && t.AssignedToDepartmentId == managedDepartmentId));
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

    private static string RoleLabel(ClaimsPrincipal user) =>
        user.IsInRole(nameof(UserRole.Supervisor)) ? UiText.T("مشرف")
        : user.IsInRole(nameof(UserRole.BranchManager)) ? UiText.T("مدير فرع")
        : user.IsInRole(nameof(UserRole.QualityManager)) ? UiText.T("مدير جودة")
        : user.IsInRole(nameof(UserRole.OperationsManager)) ? UiText.T("مدير التشغيل")
        : user.IsInRole(nameof(UserRole.MaintenanceManager)) ? UiText.T("مدير الصيانة")
        : user.IsInRole(nameof(UserRole.CEO)) ? UiText.T("الرئيس التنفيذي")
        : user.IsInRole(nameof(UserRole.SystemAdmin)) ? UiText.T("مسؤول النظام")
        : string.Empty;
}
