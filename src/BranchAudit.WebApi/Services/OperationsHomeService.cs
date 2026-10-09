using System.Security.Claims;
using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-07: the Operations Manager home («لوحة مدير التشغيل»). Composes existing shared pieces — no metric is
/// computed here that exists elsewhere:
///   maintenance numbers = IMaintenanceMetricsService (spend, budget, breakdown, projection, awaiting, unpaid,
///   decision time); «صندوق القرارات» = IDecisionInboxService; «مهامي» = MyTasksQuery; overdue sent tasks =
///   SentTasksQuery; branch rows = BranchRowsQuery; setup warnings = IDepartmentSetupService; missing work orders =
///   IWorkOrderService.BackfillCandidates.
/// Only two numbers are new and live here: the ring (mean of each active branch's average scored-audit score this
/// business month) and the per-branch overdue tickets (Ticket.IsOverdue on open tickets, as BranchHome does).
/// Branch risk order: overdue tickets ↓, last audit score ↑ (no audit last), open tickets ↓, name.
/// </summary>
public interface IOperationsHomeService
{
    Task<OperationsHomeViewModel> BuildAsync(ClaimsPrincipal principal, ApplicationUser user, string pagePath, string? tab, CancellationToken ct = default);
}

public class OperationsHomeService : IOperationsHomeService
{
    private const int MyTasksSize = 5;
    private const int AssignedOverdueSize = 4;

    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceMetricsService _metrics;
    private readonly IMaintenanceSettingsService _settings;
    private readonly IDecisionInboxService _inbox;
    private readonly IDepartmentSetupService _setup;
    private readonly IAuthorizationService _authorization;

    public OperationsHomeService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IWorkOrderService workOrders,
        IMaintenanceMetricsService metrics, IMaintenanceSettingsService settings, IDecisionInboxService inbox,
        IDepartmentSetupService setup, IAuthorizationService authorization)
    {
        _context = context;
        _userManager = userManager;
        _workOrders = workOrders;
        _metrics = metrics;
        _settings = settings;
        _inbox = inbox;
        _setup = setup;
        _authorization = authorization;
    }

    public async Task<OperationsHomeViewModel> BuildAsync(ClaimsPrincipal principal, ApplicationUser user, string pagePath, string? tab, CancellationToken ct = default)
    {
        var today = AppClock.Today;
        var monthStartUtc = MaintenanceMetricsService.MonthStartUtc;
        var end = DateTime.UtcNow.AddMinutes(1);
        var scope = await _workOrders.ScopedAsync();

        var vm = new OperationsHomeViewModel
        {
            FirstName = (user.FullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty,
            IsMorning = AppClock.Now.Hour < 12,
            Today = today,
            Settings = await _settings.GetAsync(),
            Inbox = await _inbox.BuildAsync(principal, pagePath, tab, ct)
        };

        // ---- ring: branches' average audit score this month ----
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var nextMonth = monthStart.AddMonths(1);
        // 2026-10-09: ScoredResults — a closed «زيارة مجمّعة» is one result (combined score), never its parts.
        var perBranch = await ScoredResults.OfActiveBranches(_context)
            .Where(a => a.VisitDate >= monthStart && a.VisitDate < nextMonth)
            .GroupBy(a => a.BranchId)
            .Select(g => new { BranchId = g.Key, Avg = g.Average(a => a.TotalScore), Count = g.Count() })
            .ToListAsync(ct);
        vm.RingScore = perBranch.Count == 0 ? null : Math.Round(perBranch.Average(b => b.Avg), 1);
        vm.AuditsThisMonth = perBranch.Sum(b => b.Count);
        vm.BranchesAuditedThisMonth = perBranch.Count;

        // ---- maintenance numbers (shared service) ----
        (vm.AwaitingQuotations, vm.AwaitingInvoices) = await _metrics.AwaitingOperationsAsync(scope, ct);
        vm.MonthSpend = await _metrics.SpendAsync(scope, null, monthStartUtc, end, ct);
        vm.MonthBudget = await _metrics.MonthBudgetAsync(today.Year, today.Month, ct);
        (vm.SpendPaid, vm.SpendApprovedUnpaid) = await _metrics.SpendBreakdownAsync(scope, monthStartUtc, end, ct);
        vm.MonthEndProjection = MaintenanceMetricsService.MonthEndProjection(vm.MonthSpend, today);
        (vm.UnpaidCount, vm.UnpaidTotal) = await _metrics.ApprovedUnpaidAsync(scope, ct);
        (vm.AverageDecisionHours, vm.DecisionsThisMonth) = await _metrics.ApproverDecisionHoursAsync(user.Id, monthStartUtc, end, ct);

        // ---- tasks ----
        var tasks = await MyTasksQuery.BuildAsync(_context, _userManager, user.Id, MyTasksSize, ct);
        vm.MyTasks = tasks.Rows;
        vm.MyTasksOpen = tasks.Open;
        vm.MyTasksOverdue = tasks.Overdue;
        var overdueSent = (await SentTasksQuery.BuildAsync(_context, _userManager, user.Id, ct))
            .Where(r => r.IsOverdue)
            .OrderBy(r => r.DueDate)
            .ToList();
        vm.AssignedOverdueTotal = overdueSent.Count;
        vm.AssignedOverdue = overdueSent.Take(AssignedOverdueSize).ToList();

        await LoadAlertsAsync(vm, principal, scope, ct);
        await LoadBranchesAsync(vm, scope, monthStartUtc, end, today, ct);
        return vm;
    }

    private async Task LoadAlertsAsync(OperationsHomeViewModel vm, ClaimsPrincipal principal, IQueryable<WorkOrder> scope, CancellationToken ct)
    {
        // 1) branches with work orders at stage 6–7 and no active BranchManager → stage 7 can't happen
        var canManageEmployees = (await _authorization.AuthorizeAsync(principal, Policies.ManageEmployees)).Succeeded;
        var waitingForBranch = await scope
            .Where(w => w.Stage == WorkOrderStage.Completion || w.Stage == WorkOrderStage.BranchConfirmation)
            .Select(w => new
            {
                w.TicketId,
                w.Ticket.BranchId,
                BranchName = UiLanguage.IsEnglish && w.Ticket.Branch.NameEn != null ? w.Ticket.Branch.NameEn : w.Ticket.Branch.Name
            })
            .ToListAsync(ct);
        foreach (var branch in waitingForBranch.GroupBy(w => new { w.BranchId, w.BranchName }))
        {
            if ((await _workOrders.ActiveBranchManagerIdsAsync(branch.Key.BranchId)).Count > 0)
                continue;
            vm.Alerts.Add(new OperationsAlert
            {
                Tone = "--rgb-danger",
                Icon = "user-x",
                Text = UiText.T("{0} مالوش مدير فرع نشط — أوامر العمل {1} مش هتقدر تعدّي «تأكيد الاستلام».",
                    branch.Key.BranchName, string.Join("، ", branch.Select(w => "#" + w.TicketId))),
                LinkText = canManageEmployees ? UiText.T("تعيين مدير ←") : null,
                LinkController = "Employees",
                LinkAction = "Index"
            });
        }

        // 2) maintenance tickets without a work order (the 2026-10-07 backfill)
        if ((await _authorization.AuthorizeAsync(principal, Policies.BackfillWorkOrders)).Succeeded)
        {
            var missing = await _workOrders.BackfillCandidates().CountAsync(ct);
            if (missing > 0)
                vm.Alerts.Add(new OperationsAlert
                {
                    Icon = "wrench",
                    Text = UiText.T("{0} تذكرة محولة لقسم الصيانة ومالهاش أمر عمل.", missing),
                    LinkText = UiText.T("معاينة وإنشاء أوامر العمل الناقصة ←"),
                    LinkController = "WorkOrders",
                    LinkAction = "Backfill"
                });
        }

        // 3) department setup (no maintenance department / no manager on it / MaintenanceManager on an unflagged one)
        var canManageDepartments = (await _authorization.AuthorizeAsync(principal, Policies.ManageDepartments)).Succeeded;
        foreach (var warning in (await _setup.GetWarningsAsync()).Maintenance)
            vm.Alerts.Add(new OperationsAlert
            {
                Icon = "network",
                Text = warning,
                LinkText = canManageDepartments ? UiText.T("فتح شاشة الأقسام ←") : null,
                LinkController = "Departments",
                LinkAction = "Index"
            });
    }

    private async Task LoadBranchesAsync(OperationsHomeViewModel vm, IQueryable<WorkOrder> scope, DateTime monthStartUtc, DateTime end,
        DateOnly today, CancellationToken ct)
    {
        var rows = await BranchRowsQuery.BuildAsync(_context, _userManager, ct);
        var spend = await _metrics.SpendByBranchAsync(scope, monthStartUtc, end, ct);

        // open tickets with a deadline → Ticket.IsOverdue on the two fields it reads (same as BranchHomeService)
        var withDeadline = await _context.Tickets
            .Where(t => t.DueDate != null && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .Select(t => new { t.BranchId, t.DueDate, t.Status })
            .ToListAsync(ct);
        var overdue = withDeadline
            .Where(t => new Ticket { DueDate = t.DueDate, Status = t.Status }.IsOverdue)
            .GroupBy(t => t.BranchId)
            .ToDictionary(g => g.Key, g => g.Count());

        vm.Branches = rows
            .Select(r => new OperationsBranchRow
            {
                BranchId = r.BranchId,
                BranchName = r.BranchName,
                ManagerName = r.BranchManagerName,
                LastScore = r.LastScore,
                LastAuditId = r.LastAuditId,
                LastVisitGroupId = r.LastVisitGroupId,
                LastVisitDate = r.LastVisitDate,
                OpenTickets = r.OpenTicketsCount,
                OverdueTickets = overdue.GetValueOrDefault(r.BranchId),
                MonthSpend = spend.GetValueOrDefault(r.BranchId)
            })
            // risk order (documented in maintenance-module-plan.md / dashboards.md)
            .OrderByDescending(b => b.OverdueTickets)
            .ThenBy(b => b.LastScore.HasValue ? 0 : 1)
            .ThenBy(b => b.LastScore)
            .ThenByDescending(b => b.OpenTickets)
            .ThenBy(b => b.BranchName)
            .ToList();
    }
}
