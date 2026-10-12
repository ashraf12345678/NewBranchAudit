using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-06: Maintenance module, phase 4 — «لوحة الصيانة» (design A). The MaintenanceManager's landing page
/// (Services/LandingPage); OperationsManager/QualityManager/CEO can open it too (Policies.ViewMaintenance).
///
/// Every number comes from IMaintenanceMetricsService (the same service the branches &amp; assets page uses) over the
/// caller's scoped work orders; this controller only picks periods and lists rows.
/// Period switch (?period=month|week|today): changes the spend card (+ % of budget only for the month), the
/// average repair time and the spend-by-branch section. Always "now": open / overdue / awaiting-Ops counts, the
/// action line, the worklist, pending invoices, recurring failures. Always this month: SLA compliance (top line
/// + ring). Greeting: AppClock.Now.Hour &lt; 12 → «صباح الخير» (the app's existing rule, unchanged).
/// </summary>
[Authorize(Policy = Policies.ViewMaintenance)]
public class MaintenanceHomeController : Controller
{
    private const int WorklistSize = 8;
    private const int PendingInvoicesSize = 5;
    private const int MyTasksSize = 4; // 2026-10-07: «مهامي» rows

    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceMetricsService _metrics;
    private readonly IMaintenanceSettingsService _settings;
    private readonly IAuthorizationService _authorization;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IDepartmentSetupService _setup;

    public MaintenanceHomeController(IApplicationDbContext context, IWorkOrderService workOrders,
        IMaintenanceMetricsService metrics, IMaintenanceSettingsService settings,
        IAuthorizationService authorization, UserManager<ApplicationUser> userManager,
        IDepartmentSetupService setup)
    {
        _context = context;
        _workOrders = workOrders;
        _metrics = metrics;
        _settings = settings;
        _authorization = authorization;
        _userManager = userManager;
        _setup = setup;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? period)
    {
        var p = period switch { "week" => MaintenancePeriod.Week, "today" => MaintenancePeriod.Today, _ => MaintenancePeriod.Month };
        var scope = await _workOrders.ScopedAsync();
        var now = DateTime.UtcNow;
        var end = now.AddMinutes(1);
        var from = MaintenanceMetricsService.PeriodStartUtc(p);
        var settings = await _settings.GetAsync();
        var user = await _userManager.GetUserAsync(User);

        var vm = new MaintenanceHomeViewModel
        {
            FirstName = (user?.FullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty,
            IsMorning = AppClock.Now.Hour < 12,
            Today = AppClock.Today,
            Period = p,
            IsMaintenanceManager = (await _authorization.AuthorizeAsync(User, Policies.ManageWorkOrders)).Succeeded,
            CanApprove = (await _authorization.AuthorizeAsync(User, Policies.ApproveMaintenanceSpend)).Succeeded,
            CanManageFinance = (await _authorization.AuthorizeAsync(User, Policies.ManageMaintenanceFinance)).Succeeded,
            CanValidate = (await _authorization.AuthorizeAsync(User, Policies.ValidateTickets)).Succeeded,
            Settings = settings,
            RepairTargetHours = settings.RepairTimeTargetHours
        };

        // ---- 2026-10-07: department setup warnings (QM / Ops / MaintenanceManager — not the read-only CEO) ----
        // 2026-10-09 (positions plan, phase 2): whoever acts on maintenance — approves spend or manages work orders
        // (seeded: QM, Ops, MaintenanceManager; not the read-only CEO). Was the three role names.
        if ((await _authorization.AuthorizeAsync(User, Policies.ApproveMaintenanceSpend)).Succeeded
            || (await _authorization.AuthorizeAsync(User, Policies.ManageWorkOrders)).Succeeded)
        {
            vm.SetupWarnings = (await _setup.GetWarningsAsync()).Maintenance;
            vm.CanManageDepartments = (await _authorization.AuthorizeAsync(User, Policies.ManageDepartments)).Succeeded;
        }
        vm.CanBackfill = (await _authorization.AuthorizeAsync(User, Policies.BackfillWorkOrders)).Succeeded;
        if (vm.CanBackfill)
            vm.BackfillCount = await _workOrders.BackfillCandidates().CountAsync();

        // ---- Always this month: SLA compliance ----
        (vm.SlaOnTime, vm.SlaTotal) = await _metrics.SlaComplianceAsync(scope, MaintenanceMetricsService.MonthStartUtc, end);

        // ---- Always now ----
        vm.OpenNow = await _metrics.OpenNowAsync(scope);
        vm.OpenWeekAgo = await _metrics.OpenAtAsync(scope, now.AddDays(-7));
        (vm.OverdueTotal, vm.OverdueUrgent) = await _metrics.OverdueNowAsync(scope);
        (vm.AwaitingQuotations, vm.AwaitingInvoices) = await _metrics.AwaitingOperationsAsync(scope);

        // ---- Period ----
        vm.PeriodSpend = await _metrics.SpendAsync(scope, null, from, end);
        if (p == MaintenancePeriod.Month)
            vm.MonthBudget = await _metrics.MonthBudgetAsync(vm.Today.Year, vm.Today.Month);
        vm.AverageRepairHours = await _metrics.AverageRepairHoursAsync(scope, null, from, end);
        (vm.SpendPaid, vm.SpendApprovedUnpaid) = await _metrics.SpendBreakdownAsync(scope, from, end);

        var byBranch = await _metrics.SpendByBranchAsync(scope, from, end);
        var branches = await _context.Branches
            .Select(b => new { b.Id, b.Name, b.NameEn, b.IsActive })
            .ToListAsync();
        vm.BranchNames = branches.ToDictionary(b => b.Id, b => UiLanguage.Pick(b.Name, b.NameEn));
        // 2026-10-06 (fixed layout): EVERY active branch is listed (0 when it has no spend), plus any inactive
        // branch that still has spend in the period so the bars add up to the total.
        vm.BranchSpend = branches
            .Where(b => b.IsActive || byBranch.ContainsKey(b.Id))
            .Select(b => new HomeBranchSpend { BranchId = b.Id, BranchName = vm.BranchNames[b.Id], Amount = byBranch.GetValueOrDefault(b.Id) })
            .OrderByDescending(b => b.Amount)
            .ThenBy(b => b.BranchName)
            .ToList();

        // ---- Worklist (same order as WorkOrders/Index: priority, then SLA due time) ----
        var open = scope.Where(w => w.Stage != WorkOrderStage.Closed);
        vm.OpenTotalForWorklist = vm.OpenNow;
        vm.Worklist = await open
            .OrderBy(w => w.Priority == WorkOrderPriority.Urgent ? 0
                : w.Priority == WorkOrderPriority.High ? 1
                : w.Priority == WorkOrderPriority.Normal ? 2 : 3)
            .ThenBy(w => w.SlaDueAt)
            .Take(WorklistSize)
            .Select(w => new HomeWorkRow
            {
                Id = w.Id,
                TicketId = w.TicketId,
                BranchName = UiLanguage.IsEnglish && w.Ticket.Branch.NameEn != null ? w.Ticket.Branch.NameEn : w.Ticket.Branch.Name,
                Title = w.Title,
                CategoryName = w.Category == null ? null : (UiLanguage.IsEnglish && w.Category.NameEn != null ? w.Category.NameEn : w.Category.Name),
                Priority = w.Priority,
                Stage = w.Stage,
                IsWaitingForParts = w.IsWaitingForParts,
                ExecutorName = w.ExecutorSupplier == null ? null : w.ExecutorSupplier.Name,
                SlaDueAt = w.SlaDueAt,
                Cost = w.Invoices.Where(i => i.Status != InvoiceStatus.Rejected).Sum(i => (decimal?)i.Amount)
                    ?? w.Quotations.Where(q => q.Status == QuotationStatus.Nominated || q.Status == QuotationStatus.Approved)
                        .Select(q => (decimal?)q.Total).FirstOrDefault()
            })
            .ToListAsync();

        // ---- Pending invoices (read-only for everyone but the approvers: OperationsManager / QualityManager) ----
        vm.PendingInvoices = await _context.Invoices
            .Where(i => i.Status == InvoiceStatus.PendingApproval && i.WorkOrderId != null && scope.Any(w => w.Id == i.WorkOrderId))
            .OrderBy(i => i.UpdatedAt ?? i.CreatedAt)
            .Take(PendingInvoicesSize)
            .Select(i => new HomePendingInvoice
            {
                InvoiceId = i.Id,
                WorkOrderId = i.WorkOrderId!.Value,
                TicketId = i.TicketId,
                Title = i.WorkOrder!.Title,
                BranchName = UiLanguage.IsEnglish && i.Ticket.Branch.NameEn != null ? i.Ticket.Branch.NameEn : i.Ticket.Branch.Name,
                SupplierName = i.Supplier != null ? i.Supplier.Name : null,
                InvoiceNumber = i.InvoiceNumber,
                Amount = i.Amount,
                VariancePercent = i.VariancePercent
            })
            .ToListAsync();

        // ---- Recurring failures (Phase 3 shared definition) ----
        vm.Recurring = await _metrics.RecurringAssetsAsync(scope);

        // ---- 2026-10-07: «مهامي» — the MaintenanceManager's own open tasks (the existing Tasks feature) ----
        if (vm.IsMaintenanceManager && user is not null)
            await LoadMyTasksAsync(vm, user.Id);

        vm.ActionItems = await BuildActionItemsAsync(vm, scope);
        return View(vm);
    }

    /// <summary>
    /// WorkTasks assigned to <paramref name="userId"/> that are still Pending. 2026-10-07: the rules moved to
    /// Services/MyTasksQuery (shared with the Operations Manager home) — same list, same counts.
    /// </summary>
    private async Task LoadMyTasksAsync(MaintenanceHomeViewModel vm, string userId)
    {
        var tasks = await MyTasksQuery.BuildAsync(_context, _userManager, userId, MyTasksSize);
        vm.MyTasksOpen = tasks.Open;
        vm.MyTasksOverdue = tasks.Overdue;
        vm.MyTasksNew = tasks.New;
        vm.MyTasks = tasks.Rows;
    }

    /// <summary>
    /// The greeting card's action line: what THIS viewer has to do, only non-zero items. The MaintenanceManager never
    /// approves, so its line is about its own work (overdue, to assess, quotations, rejected invoices, work sent back,
    /// ready to send). The OperationsManager's and (2026-10-07) the QualityManager's are their approvals + closures.
    /// Stored nowhere — counts only.
    /// </summary>
    private async Task<List<HomeActionItem>> BuildActionItemsAsync(MaintenanceHomeViewModel vm, IQueryable<WorkOrder> scope)
    {
        var items = new List<HomeActionItem>();
        void Add(int count, string text, string url, string tone)
        {
            if (count > 0)
                items.Add(new HomeActionItem { Text = text, Url = url, Tone = tone });
        }
        string Wo(object values) => Url.Action("Index", "WorkOrders", values)!;

        if (vm.IsMaintenanceManager)
        {
            var toAssess = await scope.CountAsync(w => w.Stage == WorkOrderStage.TicketReceived || w.Stage == WorkOrderStage.Assessment);
            var quotingAfterRejection = await scope.CountAsync(w => w.Stage == WorkOrderStage.Quotation
                && w.Quotations.Any(q => q.Status == QuotationStatus.Rejected));
            var quoting = await scope.CountAsync(w => w.Stage == WorkOrderStage.Quotation) - quotingAfterRejection;
            var rejectedInvoices = await _context.Invoices.CountAsync(i => i.Status == InvoiceStatus.Rejected
                && i.WorkOrderId != null && i.WorkOrder!.Stage != WorkOrderStage.Closed && scope.Any(w => w.Id == i.WorkOrderId));
            var sentBack = await scope.CountAsync(w => w.Stage == WorkOrderStage.Execution && w.Ticket.Status == TicketStatus.Reopened);
            var toSend = await scope.CountAsync(w => w.Stage == WorkOrderStage.Completion);

            Add(vm.OverdueTotal, UiText.T("{0} أوامر متأخرة عن الـSLA", vm.OverdueTotal), Wo(new { overdue = true }), "--rgb-danger");
            // 2026-10-07: «مهامي» counts (WorkTasks assigned to this MaintenanceManager)
            var tasksUrl = Url.Action("Index", "Tasks")!;
            Add(vm.MyTasksOverdue, UiText.T("{0} مهام متأخرة", vm.MyTasksOverdue), tasksUrl, "--rgb-danger");
            Add(vm.MyTasksNew, UiText.T("{0} مهام جديدة", vm.MyTasksNew), tasksUrl, "--rgb-warning");
            Add(sentBack, UiText.T("{0} رجعت للتنفيذ (رفض الفرع أو إعادة فتح)", sentBack), Wo(new { stage = WorkOrderStage.Execution }), "--rgb-danger");
            Add(quotingAfterRejection, UiText.T("{0} عرض سعر مرفوض محتاج بديل", quotingAfterRejection), Wo(new { stage = WorkOrderStage.Quotation }), "--rgb-warning");
            Add(rejectedInvoices, UiText.T("{0} فواتير مرفوضة محتاجة تعديل", rejectedInvoices),
                Url.Action("Index", "MaintenanceInvoices", new { status = InvoiceStatus.Rejected })!, "--rgb-warning");
            Add(toAssess, UiText.T("{0} محتاجة تقييم", toAssess), Wo(new { }), "--rgb-info");
            Add(quoting, UiText.T("{0} محتاجة عروض أسعار", quoting), Wo(new { stage = WorkOrderStage.Quotation }), "--rgb-info");
            Add(toSend, UiText.T("{0} محتاجة صور «بعد»/فاتورة وإرسال للفرع", toSend), Wo(new { stage = WorkOrderStage.Completion }), "--rgb-accent");
            return items;
        }

        if (vm.CanApprove)
        {
            var approvals = vm.AwaitingQuotations + vm.AwaitingInvoices;
            Add(approvals, UiText.T("{0} طلبات بانتظار اعتمادك", approvals), Url.Action("Index", "MaintenanceApprovals")!, "--rgb-warning");
        }
        if (vm.CanValidate)
        {
            var toClose = await scope.CountAsync(w => w.Stage == WorkOrderStage.Closure);
            Add(toClose, UiText.T("{0} أوامر بانتظار الإغلاق", toClose), Wo(new { stage = WorkOrderStage.Closure }), "--rgb-info");
        }
        return items;
    }
}
