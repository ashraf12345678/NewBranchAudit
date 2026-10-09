using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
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
/// 2026-10-06: Maintenance module, phase 1 — the Operations Manager's approval queue («اعتماد الصيانة»).
/// No design exists; built in the app's admin style.
///
/// Policies.ApproveMaintenanceSpend: the MaintenanceManager (and CEO) get AccessDenied on every action here,
/// including a forged POST. Approve: the nominated quotation → Approved, the work order's other collected
/// quotations → NotSelected, its executor = the supplier, stage 4 → 5 (Execution). Reject: reason mandatory,
/// quotation → Rejected (kept), stage → 3 so the Maintenance Manager nominates another or collects new ones.
/// Both write MaintenanceApprovalLog and notify the maintenance handler. Invoices join this queue in phase 2.
///
/// 2026-10-07: approvers = OperationsManager OR QualityManager — whoever acts first, one decision is enough.
/// Double-action guard: every approve/reject first CLAIMS the row with a conditional UPDATE
/// (… WHERE Status = Nominated / PendingApproval) inside a transaction. SQL Server holds that row lock until
/// commit, so a second, simultaneous decision waits, then matches 0 rows and is refused with «اعتمده/رفضه:
/// {name} · {role}» — the status is re-checked in the database, not only in the UI. The log records the
/// approver's role (WorkOrderService.ApproverRole). MarkPaid stays OperationsManager-only (ManageMaintenanceFinance).
/// </summary>
[Authorize(Policy = Policies.ApproveMaintenanceSpend)]
public class MaintenanceApprovalsController : Controller
{
    private const int HistorySize = 50;

    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceSettingsService _settings;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IBranchAccessService _branchAccess;

    public MaintenanceApprovalsController(IApplicationDbContext context, IWorkOrderService workOrders,
        IMaintenanceSettingsService settings, UserManager<ApplicationUser> userManager, IBranchAccessService branchAccess)
    {
        _context = context;
        _workOrders = workOrders;
        _settings = settings;
        _userManager = userManager;
        _branchAccess = branchAccess;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var scoped = await _workOrders.ScopedAsync();

        var pending = await _context.Quotations
            .Where(q => q.Status == QuotationStatus.Nominated
                && q.WorkOrder.Stage == WorkOrderStage.QuoteApproval
                && scoped.Any(w => w.Id == q.WorkOrderId))
            .OrderBy(q => q.NominatedAt)
            .Select(q => new PendingQuotationRow
            {
                QuotationId = q.Id,
                WorkOrderId = q.WorkOrderId,
                TicketId = q.WorkOrder.TicketId,
                Title = q.WorkOrder.Title,
                BranchName = UiLanguage.IsEnglish && q.WorkOrder.Ticket.Branch.NameEn != null ? q.WorkOrder.Ticket.Branch.NameEn : q.WorkOrder.Ticket.Branch.Name,
                Priority = q.WorkOrder.Priority,
                SupplierName = q.Supplier.Name,
                Description = q.Description,
                PreTaxAmount = q.PreTaxAmount,
                VatAmount = q.VatAmount,
                Total = q.Total,
                WarrantyText = q.WarrantyText,
                FileUrl = q.FileUrl,
                NominatedAt = q.NominatedAt,
                QuotationCount = q.WorkOrder.Quotations.Count
            })
            .ToListAsync();

        // 2026-10-06 (phase 2): maintenance invoices waiting for approval (old resolve-form invoices are
        // Approved and never appear here).
        var pendingInvoices = await _context.Invoices
            .Where(i => i.Status == InvoiceStatus.PendingApproval && i.WorkOrderId != null
                && scoped.Any(w => w.Id == i.WorkOrderId))
            .OrderBy(i => i.UpdatedAt ?? i.CreatedAt)
            .Select(i => new PendingInvoiceRow
            {
                InvoiceId = i.Id,
                WorkOrderId = i.WorkOrderId!.Value,
                TicketId = i.TicketId,
                Title = i.WorkOrder!.Title,
                BranchName = UiLanguage.IsEnglish && i.Ticket.Branch.NameEn != null ? i.Ticket.Branch.NameEn : i.Ticket.Branch.Name,
                SupplierName = i.Supplier != null ? i.Supplier.Name : null,
                InvoiceNumber = i.InvoiceNumber,
                PreTaxAmount = i.PreTaxAmount,
                VatAmount = i.VatAmount,
                Total = i.Amount,
                QuotationTotal = i.Quotation != null ? i.Quotation.Total : null,
                VariancePercent = i.VariancePercent,
                VarianceReason = i.VarianceReason,
                FileUrl = i.ImageUrl,
                SubmittedAt = i.UpdatedAt ?? i.CreatedAt,
                IsResubmission = i.UpdatedAt != null
            })
            .ToListAsync();

        var logs = await _context.MaintenanceApprovalLogs
            .OrderByDescending(l => l.At)
            .Take(HistorySize)
            .ToListAsync();

        var workOrderIds = logs.Where(l => l.WorkOrderId.HasValue).Select(l => l.WorkOrderId!.Value).Distinct().ToList();
        var workOrderInfo = await scoped
            .Where(w => workOrderIds.Contains(w.Id))
            .Select(w => new { w.Id, w.TicketId, w.Title })
            .ToDictionaryAsync(w => w.Id);
        var actorIds = logs.Select(l => l.ActorUserId).Distinct().ToList();
        var names = await _userManager.Users
            .Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName);

        var history = logs
            .Where(l => l.WorkOrderId is null || workOrderInfo.ContainsKey(l.WorkOrderId.Value))
            .Select(l =>
            {
                var info = l.WorkOrderId is int woId && workOrderInfo.TryGetValue(woId, out var x) ? x : null;
                return new ApprovalHistoryRow
                {
                    At = l.At,
                    Action = l.Action,
                    EntityType = l.EntityType,
                    Amount = l.Amount,
                    Reason = l.Reason,
                    ActorName = names.TryGetValue(l.ActorUserId, out var n) ? n : UiText.T("غير معروف"),
                    ActorRole = l.ActorRole,
                    WorkOrderId = l.WorkOrderId,
                    TicketId = info?.TicketId,
                    WorkOrderTitle = info?.Title
                };
            })
            .ToList();

        return View(new MaintenanceApprovalsViewModel
        {
            Pending = pending,
            PendingInvoices = pendingInvoices,
            History = history,
            Settings = await _settings.GetAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int quotationId, string? returnUrl)
    {
        var quotation = await LoadNominatedAsync(quotationId);
        if (quotation is null)
            return BackTo(returnUrl, await QuotationRefusalAsync(quotationId));

        await using var tx = await Db.Database.BeginTransactionAsync();
        if (!await ClaimQuotationAsync(quotation.Id, QuotationStatus.Approved))
        {
            await tx.RollbackAsync();
            return BackTo(returnUrl, await QuotationRefusalAsync(quotationId));
        }

        var workOrder = quotation.WorkOrder;
        var now = DateTime.UtcNow;
        var role = WorkOrderService.ApproverRole(User);

        quotation.Status = QuotationStatus.Approved;
        quotation.DecidedById = CurrentUserId;
        quotation.DecidedAt = now;
        quotation.UpdatedAt = now;
        quotation.UpdatedBy = CurrentUserId;

        var others = await _context.Quotations
            .Where(q => q.WorkOrderId == workOrder.Id && q.Id != quotation.Id && q.Status == QuotationStatus.Collected)
            .ToListAsync();
        foreach (var q in others)
            q.Status = QuotationStatus.NotSelected;

        workOrder.ExecutorSupplierId = quotation.SupplierId;

        _context.MaintenanceApprovalLogs.Add(new MaintenanceApprovalLog
        {
            EntityType = MaintenanceApprovalEntity.Quotation,
            EntityId = quotation.Id,
            WorkOrderId = workOrder.Id,
            Action = MaintenanceApprovalAction.Approved,
            Amount = quotation.Total,
            ActorUserId = CurrentUserId,
            ActorRole = role,
            At = now
        });
        _workOrders.Move(workOrder, WorkOrderStage.Execution, CurrentUserId, role,
            $"اعتماد عرض {quotation.Supplier.Name}"); // stored → Arabic (rule 11)
        await _context.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync();

        await _workOrders.NotifyMaintenanceHandlersAsync(workOrder,
            $"تم اعتماد عرض السعر — أمر عمل #{workOrder.TicketId}: {workOrder.Title}. ابدأ التنفيذ.", CurrentUserId);

        TempData["ToastSuccess"] = UiText.T("تم اعتماد عرض السعر — أمر العمل انتقل للتنفيذ.");
        return BackTo(returnUrl, null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int quotationId, string? reason, string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return BackTo(returnUrl, UiText.T("لازم تكتب سبب رفض عرض السعر."));

        var quotation = await LoadNominatedAsync(quotationId);
        if (quotation is null)
            return BackTo(returnUrl, await QuotationRefusalAsync(quotationId));

        await using var tx = await Db.Database.BeginTransactionAsync();
        if (!await ClaimQuotationAsync(quotation.Id, QuotationStatus.Rejected))
        {
            await tx.RollbackAsync();
            return BackTo(returnUrl, await QuotationRefusalAsync(quotationId));
        }

        var workOrder = quotation.WorkOrder;
        var now = DateTime.UtcNow;
        var role = WorkOrderService.ApproverRole(User);
        var trimmed = reason.Trim().Length > 1000 ? reason.Trim()[..1000] : reason.Trim();

        quotation.Status = QuotationStatus.Rejected;
        quotation.DecisionReason = trimmed;
        quotation.DecidedById = CurrentUserId;
        quotation.DecidedAt = now;
        quotation.UpdatedAt = now;
        quotation.UpdatedBy = CurrentUserId;

        _context.MaintenanceApprovalLogs.Add(new MaintenanceApprovalLog
        {
            EntityType = MaintenanceApprovalEntity.Quotation,
            EntityId = quotation.Id,
            WorkOrderId = workOrder.Id,
            Action = MaintenanceApprovalAction.Rejected,
            Amount = quotation.Total,
            Reason = trimmed,
            ActorUserId = CurrentUserId,
            ActorRole = role,
            At = now
        });
        _workOrders.Move(workOrder, WorkOrderStage.Quotation, CurrentUserId, role, trimmed);
        await _context.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync();

        await _workOrders.NotifyMaintenanceHandlersAsync(workOrder,
            $"تم رفض عرض السعر — أمر عمل #{workOrder.TicketId}: {trimmed}", CurrentUserId);

        TempData["ToastSuccess"] = UiText.T("تم رفض عرض السعر — رجع أمر العمل لمرحلة «عرض السعر».");
        return BackTo(returnUrl, null);
    }

    // ===================== Invoices (phase 2) =====================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveInvoice(int invoiceId, string? returnUrl)
    {
        var invoice = await LoadInvoiceAsync(invoiceId);
        if (invoice is null || invoice.Status != InvoiceStatus.PendingApproval || invoice.WorkOrder is null)
            return BackTo(returnUrl, await InvoiceRefusalAsync(invoiceId));

        await using var tx = await Db.Database.BeginTransactionAsync();
        if (!await ClaimInvoiceAsync(invoice.Id, InvoiceStatus.Approved))
        {
            await tx.RollbackAsync();
            return BackTo(returnUrl, await InvoiceRefusalAsync(invoiceId));
        }

        var now = DateTime.UtcNow;
        invoice.Status = InvoiceStatus.Approved;
        invoice.ApprovedById = CurrentUserId;
        invoice.ApprovedAt = now;
        invoice.UpdatedAt = now;
        _context.MaintenanceApprovalLogs.Add(InvoiceLog(invoice, MaintenanceApprovalAction.Approved, null));
        await _context.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync();

        await _workOrders.NotifyMaintenanceHandlersAsync(invoice.WorkOrder,
            $"تم اعتماد الفاتورة {invoice.InvoiceNumber} — أمر عمل #{invoice.TicketId}", CurrentUserId);

        TempData["ToastSuccess"] = UiText.T("تم اعتماد الفاتورة.");
        return BackTo(returnUrl, null);
    }

    /// <summary>Reject (reason mandatory) → back to the Maintenance Manager to correct and resubmit the same row.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectInvoice(int invoiceId, string? reason, string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return BackTo(returnUrl, UiText.T("لازم تكتب سبب رفض الفاتورة."));

        var invoice = await LoadInvoiceAsync(invoiceId);
        if (invoice is null || invoice.Status != InvoiceStatus.PendingApproval || invoice.WorkOrder is null)
            return BackTo(returnUrl, await InvoiceRefusalAsync(invoiceId));

        await using var tx = await Db.Database.BeginTransactionAsync();
        if (!await ClaimInvoiceAsync(invoice.Id, InvoiceStatus.Rejected))
        {
            await tx.RollbackAsync();
            return BackTo(returnUrl, await InvoiceRefusalAsync(invoiceId));
        }

        var trimmed = reason.Trim().Length > 1000 ? reason.Trim()[..1000] : reason.Trim();
        invoice.Status = InvoiceStatus.Rejected;
        invoice.RejectionReason = trimmed;
        invoice.UpdatedAt = DateTime.UtcNow;
        _context.MaintenanceApprovalLogs.Add(InvoiceLog(invoice, MaintenanceApprovalAction.Rejected, trimmed));
        await _context.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync();

        await _workOrders.NotifyMaintenanceHandlersAsync(invoice.WorkOrder,
            $"تم رفض الفاتورة {invoice.InvoiceNumber} — أمر عمل #{invoice.TicketId}: {trimmed}. عدّلها وأعد إرسالها.", CurrentUserId);

        TempData["ToastSuccess"] = UiText.T("تم رفض الفاتورة — رجعت لمدير الصيانة للتعديل.");
        return BackTo(returnUrl, null);
    }

    /// <summary>
    /// Approved → Paid. OperationsManager only (ManageMaintenanceFinance on top of the controller's policy — the
    /// QualityManager can approve but never mark paid). Allowed after the work order is closed too, and for the
    /// old resolve-form invoices (Approved, no work order).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageMaintenanceFinance)]
    public async Task<IActionResult> MarkPaid(int invoiceId, string? returnUrl)
    {
        var invoice = await LoadInvoiceAsync(invoiceId);
        if (invoice is null || invoice.Status != InvoiceStatus.Approved)
            return BackTo(returnUrl, UiText.T("الفاتورة لازم تكون معتمدة قبل تسجيلها مدفوعة."));

        var now = DateTime.UtcNow;
        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidById = CurrentUserId;
        invoice.PaidAt = now;
        invoice.UpdatedAt = now;
        _context.MaintenanceApprovalLogs.Add(InvoiceLog(invoice, MaintenanceApprovalAction.Paid, null));
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم تسجيل الفاتورة مدفوعة.");
        return BackTo(returnUrl, null);
    }

    /// <summary>An invoice in scope: a work-order invoice on a work order the caller may see, or an old resolve-form invoice on an accessible branch.</summary>
    private async Task<Invoice?> LoadInvoiceAsync(int invoiceId)
    {
        var invoice = await _context.Invoices
            .Include(i => i.Ticket)
            .Include(i => i.WorkOrder).ThenInclude(w => w!.Ticket)
            .FirstOrDefaultAsync(i => i.Id == invoiceId);
        if (invoice is null)
            return null;

        if (invoice.WorkOrderId is int woId)
            return await (await _workOrders.ScopedAsync()).AnyAsync(w => w.Id == woId) ? invoice : null;
        return await _branchAccess.CanAccessBranchAsync(invoice.Ticket.BranchId) ? invoice : null;
    }

    private MaintenanceApprovalLog InvoiceLog(Invoice invoice, MaintenanceApprovalAction action, string? reason) => new()
    {
        EntityType = MaintenanceApprovalEntity.Invoice,
        EntityId = invoice.Id,
        WorkOrderId = invoice.WorkOrderId,
        Action = action,
        Amount = invoice.Amount,
        Reason = reason,
        ActorUserId = CurrentUserId,
        ActorRole = WorkOrderService.ApproverRole(User),
        At = DateTime.UtcNow
    };

    private DbContext Db => (DbContext)_context;

    /// <summary>
    /// 2026-10-07 double-action guard: Nominated → <paramref name="to"/> only if it is STILL Nominated in the
    /// database. Run inside the caller's transaction, so the row stays locked until the full decision is saved.
    /// </summary>
    private async Task<bool> ClaimQuotationAsync(int quotationId, QuotationStatus to) =>
        await _context.Quotations
            .Where(q => q.Id == quotationId && q.Status == QuotationStatus.Nominated)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.Status, to)) == 1;

    /// <summary>Same guard for invoices: PendingApproval → <paramref name="to"/> only if still pending.</summary>
    private async Task<bool> ClaimInvoiceAsync(int invoiceId, InvoiceStatus to) =>
        await _context.Invoices
            .Where(i => i.Id == invoiceId && i.Status == InvoiceStatus.PendingApproval)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, to)) == 1;

    /// <summary>Why a quotation decision was refused: already decided by someone (who + role), or simply not waiting.</summary>
    private async Task<string> QuotationRefusalAsync(int quotationId)
    {
        var decided = await _context.Quotations.AnyAsync(q => q.Id == quotationId
            && (q.Status == QuotationStatus.Approved || q.Status == QuotationStatus.Rejected));
        return await RefusalAsync(MaintenanceApprovalEntity.Quotation, quotationId, decided,
            UiText.T("عرض السعر ده مش بانتظار الاعتماد."));
    }

    private async Task<string> InvoiceRefusalAsync(int invoiceId)
    {
        var decided = await _context.Invoices.AnyAsync(i => i.Id == invoiceId && i.WorkOrderId != null
            && (i.Status == InvoiceStatus.Approved || i.Status == InvoiceStatus.Rejected || i.Status == InvoiceStatus.Paid));
        return await RefusalAsync(MaintenanceApprovalEntity.Invoice, invoiceId, decided,
            UiText.T("الفاتورة دي مش بانتظار الاعتماد."));
    }

    private async Task<string> RefusalAsync(MaintenanceApprovalEntity entity, int id, bool decided, string notWaiting)
    {
        if (!decided || !(await _workOrders.GetDecisionsAsync(entity, new[] { id })).TryGetValue(id, out var d))
            return notWaiting;
        return d.Action == MaintenanceApprovalAction.Approved
            ? UiText.T("تم اتخاذ القرار بالفعل — اعتمده: {0} · {1} ({2}). مفيش إجراء مطلوب منك.", d.ActorName, d.RoleLabel, MaintenanceText.When(d.At))
            : UiText.T("تم اتخاذ القرار بالفعل — رفضه: {0} · {1} ({2}). مفيش إجراء مطلوب منك.", d.ActorName, d.RoleLabel, MaintenanceText.When(d.At));
    }

    /// <summary>A nominated quotation on a work order waiting for approval, within the caller's scope.</summary>
    private async Task<Quotation?> LoadNominatedAsync(int quotationId)
    {
        var scoped = await _workOrders.ScopedAsync();
        return await _context.Quotations
            .Include(q => q.Supplier)
            .Include(q => q.WorkOrder).ThenInclude(w => w.Ticket)
            .FirstOrDefaultAsync(q => q.Id == quotationId
                && q.Status == QuotationStatus.Nominated
                && q.WorkOrder.Stage == WorkOrderStage.QuoteApproval
                && scoped.Any(w => w.Id == q.WorkOrderId));
    }

    private IActionResult BackTo(string? returnUrl, string? error)
    {
        if (error is not null)
            TempData["ToastError"] = error;
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }
}
