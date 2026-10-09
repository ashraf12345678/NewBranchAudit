using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-06: Maintenance module, phase 2 — «فواتير الصيانة» (design 5: stat boxes, status tabs, search,
/// filters, upload drawer). The old read-only Invoices page (InvoicesController, ViewDashboard) is unchanged.
///
/// Index = Policies.ViewMaintenance. Rows: every invoice for the full-access roles (QM/Ops/CEO — incl. the old
/// resolve-form invoices, which are Approved and can still be marked Paid); the MaintenanceManager sees only
/// invoices of work orders in its scope. Create/Resubmit = Policies.ManageWorkOrders (MaintenanceManager).
/// Approve/Reject (ApproveMaintenanceSpend: QM or Ops) and MarkPaid (ManageMaintenanceFinance: Ops only) live in MaintenanceApprovalsController.
///
/// Invoice rules (decided 2026-10-06): only at stage 6 on a work order with an APPROVED quotation and not
/// «بدون تكلفة»; file (image or PDF) mandatory; invoice number unique per supplier; VAT defaults from settings
/// (0 for a non-VAT-registered supplier), editable, 0 allowed; Total = pre-tax + VAT; variance of the work
/// order's non-rejected invoices vs the approved quotation above 10% → reason mandatory. A rejected invoice is
/// corrected and resubmitted as the same row while the work order isn't closed.
/// </summary>
[Authorize(Policy = Policies.ViewMaintenance)]
public class MaintenanceInvoicesController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceSettingsService _settings;
    private readonly IFileStorageService _fileStorage;
    private readonly IBranchAccessService _branchAccess;
    private readonly IAuthorizationService _authorization;

    public MaintenanceInvoicesController(IApplicationDbContext context, IWorkOrderService workOrders,
        IMaintenanceSettingsService settings, IFileStorageService fileStorage, IBranchAccessService branchAccess,
        IAuthorizationService authorization)
    {
        _context = context;
        _workOrders = workOrders;
        _settings = settings;
        _fileStorage = fileStorage;
        _branchAccess = branchAccess;
        _authorization = authorization;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<IActionResult> Index(InvoiceStatus? status, string? q, int? branchId, int? supplierId,
        DateOnly? from, DateOnly? to, int? newInvoiceFor)
    {
        var scoped = await ScopedInvoicesAsync();
        var monthStartUtc = AppClock.StartOfDayUtc(new DateOnly(AppClock.Today.Year, AppClock.Today.Month, 1));

        var vm = new MaintenanceInvoicesViewModel
        {
            FilterStatus = status,
            Search = q,
            FilterBranchId = branchId,
            FilterSupplierId = supplierId,
            From = from,
            To = to,
            Settings = await _settings.GetAsync(),
            CanUpload = (await _authorization.AuthorizeAsync(User, Policies.ManageWorkOrders)).Succeeded,
            CanApprove = (await _authorization.AuthorizeAsync(User, Policies.ApproveMaintenanceSpend)).Succeeded,
            CanMarkPaid = (await _authorization.AuthorizeAsync(User, Policies.ManageMaintenanceFinance)).Succeeded,
            OpenForWorkOrderId = newInvoiceFor
        };

        // Stat boxes — real totals over everything the caller can see (not the filtered list).
        var pending = await scoped.Where(i => i.Status == InvoiceStatus.PendingApproval).Select(i => i.Amount).ToListAsync();
        var unpaid = await scoped.Where(i => i.Status == InvoiceStatus.Approved).Select(i => i.Amount).ToListAsync();
        var paid = await scoped.Where(i => i.Status == InvoiceStatus.Paid && i.PaidAt >= monthStartUtc).Select(i => i.Amount).ToListAsync();
        vm.PendingCount = pending.Count; vm.PendingTotal = pending.Sum();
        vm.ApprovedUnpaidCount = unpaid.Count; vm.ApprovedUnpaidTotal = unpaid.Sum();
        vm.PaidThisMonthCount = paid.Count; vm.PaidThisMonthTotal = paid.Sum();

        var query = scoped;
        if (status.HasValue)
            query = query.Where(i => i.Status == status.Value);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(i => (i.InvoiceNumber != null && i.InvoiceNumber.Contains(term))
                || (i.Supplier != null && i.Supplier.Name.Contains(term)));
        }
        if (branchId.HasValue)
            query = query.Where(i => i.Ticket.BranchId == branchId.Value);
        if (supplierId.HasValue)
            query = query.Where(i => i.SupplierId == supplierId.Value);
        if (from.HasValue)
        {
            var fromUtc = AppClock.StartOfDayUtc(from.Value);
            query = query.Where(i => i.CreatedAt >= fromUtc);
        }
        if (to.HasValue)
        {
            var toUtc = AppClock.StartOfDayUtc(to.Value.AddDays(1));
            query = query.Where(i => i.CreatedAt < toUtc);
        }

        vm.Rows = await query
            .OrderByDescending(i => i.Status == InvoiceStatus.PendingApproval)
            .ThenByDescending(i => i.CreatedAt)
            .Select(i => new MaintenanceInvoiceRow
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                SupplierId = i.SupplierId,
                SupplierName = i.Supplier != null ? i.Supplier.Name : null,
                TicketId = i.TicketId,
                WorkOrderId = i.WorkOrderId,
                BranchName = UiLanguage.IsEnglish && i.Ticket.Branch.NameEn != null ? i.Ticket.Branch.NameEn : i.Ticket.Branch.Name,
                CategoryName = i.WorkOrder != null && i.WorkOrder.Category != null
                    ? (UiLanguage.IsEnglish && i.WorkOrder.Category.NameEn != null ? i.WorkOrder.Category.NameEn : i.WorkOrder.Category.Name)
                    : null,
                CreatedAt = i.CreatedAt,
                PreTaxAmount = i.PreTaxAmount,
                VatAmount = i.VatAmount,
                Total = i.Amount,
                Status = i.Status,
                VariancePercent = i.VariancePercent,
                VarianceReason = i.VarianceReason,
                RejectionReason = i.RejectionReason,
                FileUrl = i.ImageUrl,
                PaidAt = i.PaidAt,
                WorkOrderClosed = i.WorkOrder != null && i.WorkOrder.Stage == WorkOrderStage.Closed,
                QuotationTotal = i.Quotation != null ? i.Quotation.Total : null,
                OtherInvoicesTotal = i.WorkOrderId == null ? 0
                    : _context.Invoices.Where(o => o.WorkOrderId == i.WorkOrderId && o.Id != i.Id && o.Status != InvoiceStatus.Rejected).Sum(o => (decimal?)o.Amount) ?? 0
            })
            .ToListAsync();

        // 2026-10-07: «اعتمده/رفضه: {name} · {role}» (QM or Ops) from MaintenanceApprovalLog.
        var decisions = await _workOrders.GetDecisionsAsync(MaintenanceApprovalEntity.Invoice,
            vm.Rows.Where(r => !r.IsLegacy).Select(r => r.Id).ToList());
        foreach (var r in vm.Rows)
            r.Decision = decisions.GetValueOrDefault(r.Id);

        vm.Branches =(await scoped.Select(i => new { i.Ticket.Branch.Id, i.Ticket.Branch.Name, i.Ticket.Branch.NameEn }).Distinct().ToListAsync())
            .Select(b => new MaintenanceOption { Id = b.Id, Name = UiLanguage.Pick(b.Name, b.NameEn) })
            .OrderBy(b => b.Name).ToList();

        var suppliers = await _context.Suppliers.OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.Name, s.IsVatRegistered, s.IsActive }).ToListAsync();
        vm.Suppliers = suppliers.Select(s => new MaintenanceOption { Id = s.Id, Name = s.Name }).ToList();

        if (vm.CanUpload)
        {
            vm.DrawerSuppliers = suppliers.Where(s => s.IsActive)
                .Select(s => new InvoiceDrawerSupplier { Id = s.Id, Name = s.Name, IsVatRegistered = s.IsVatRegistered })
                .ToList();
            vm.UploadableWorkOrders = await (await _workOrders.ScopedAsync())
                .Where(w => w.Stage == WorkOrderStage.Completion && !w.NoCost
                    && w.Quotations.Any(qt => qt.Status == QuotationStatus.Approved))
                .OrderBy(w => w.TicketId)
                .Select(w => new InvoiceDrawerWorkOrder
                {
                    Id = w.Id,
                    TicketId = w.TicketId,
                    Title = w.Title,
                    BranchName = UiLanguage.IsEnglish && w.Ticket.Branch.NameEn != null ? w.Ticket.Branch.NameEn : w.Ticket.Branch.Name,
                    QuotationTotal = w.Quotations.Where(qt => qt.Status == QuotationStatus.Approved).Select(qt => qt.Total).First(),
                    QuotationSupplierId = w.Quotations.Where(qt => qt.Status == QuotationStatus.Approved).Select(qt => qt.SupplierId).First(),
                    OtherInvoicesTotal = w.Invoices.Where(i => i.Status != InvoiceStatus.Rejected).Sum(i => (decimal?)i.Amount) ?? 0
                })
                .ToListAsync();
        }

        return View(vm);
    }

    // ===================== Upload / resubmit (MaintenanceManager) =====================

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> Create(InvoiceInputModel input, string? returnUrl)
    {
        var workOrder = input.WorkOrderId.HasValue
            ? await (await _workOrders.ScopedAsync())
                .Include(w => w.Ticket)
                .Include(w => w.Quotations)
                .FirstOrDefaultAsync(w => w.Id == input.WorkOrderId.Value)
            : null;
        if (workOrder is null)
            return BackTo(returnUrl, UiText.T("لازم تختار أمر العمل."));
        if (workOrder.Stage != WorkOrderStage.Completion)
            return BackTo(returnUrl, UiText.T("الفاتورة بتترفع بعد «إنهاء التنفيذ» وقبل الإرسال للفرع."));
        if (workOrder.NoCost)
            return BackTo(returnUrl, UiText.T("أمر العمل ده «بدون تكلفة» — مالوش فاتورة."));

        var quotation = workOrder.Quotations.FirstOrDefault(q => q.Status == QuotationStatus.Approved);
        if (quotation is null)
            return BackTo(returnUrl, UiText.T("مينفعش ترفع فاتورة لأمر عمل مالوش عرض سعر معتمد."));

        if (input.File is not { Length: > 0 })
            return BackTo(returnUrl, UiText.T("لازم ترفع ملف الفاتورة (PDF أو صورة)."));

        var otherTotal = await _context.Invoices
            .Where(i => i.WorkOrderId == workOrder.Id && i.Status != InvoiceStatus.Rejected)
            .SumAsync(i => (decimal?)i.Amount) ?? 0;
        var (values, error) = await ValidateAsync(input, quotation, otherTotal, excludeInvoiceId: null);
        if (error is not null)
            return BackTo(returnUrl, error);

        var invoice = new Invoice
        {
            TicketId = workOrder.TicketId,
            WorkOrderId = workOrder.Id,
            QuotationId = quotation.Id,
            CreatedById = CurrentUserId,
            CreatedAt = DateTime.UtcNow,
            Status = InvoiceStatus.PendingApproval,
            ImageUrl = await SaveFileAsync(input.File)
        };
        Apply(invoice, values!);
        _context.Invoices.Add(invoice);

        if (!await TrySaveAsync())
            return BackTo(returnUrl, DuplicateMessage(values!.InvoiceNumber));

        _context.MaintenanceApprovalLogs.Add(Log(invoice, MaintenanceApprovalAction.Submitted, null));
        await _context.SaveChangesAsync(CancellationToken.None);

        await _workOrders.NotifyApproversAsync(workOrder,
            $"فاتورة بانتظار اعتمادك — أمر عمل #{workOrder.TicketId}: {workOrder.Title}");

        TempData["ToastSuccess"] = UiText.T("تم رفع الفاتورة وإرسالها للاعتماد.");
        return BackTo(returnUrl, null);
    }

    /// <summary>Corrects a REJECTED invoice and sends the same row back to PendingApproval (the log keeps every version's amount).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> Resubmit(int invoiceId, InvoiceInputModel input, string? returnUrl)
    {
        var scopedWorkOrders = await _workOrders.ScopedAsync();
        var invoice = await _context.Invoices
            .Include(i => i.WorkOrder).ThenInclude(w => w!.Ticket)
            .Include(i => i.Quotation)
            .FirstOrDefaultAsync(i => i.Id == invoiceId && i.WorkOrderId != null && scopedWorkOrders.Any(w => w.Id == i.WorkOrderId));
        if (invoice is null)
            return NotFound();
        if (invoice.Status != InvoiceStatus.Rejected)
            return BackTo(returnUrl, UiText.T("الفاتورة دي مش مرفوضة — مفيش حاجة تتعدل."));
        if (invoice.WorkOrder!.Stage == WorkOrderStage.Closed)
            return BackTo(returnUrl, UiText.T("أمر العمل اتقفل بالفعل."));
        if (invoice.Quotation is null || invoice.Quotation.Status != QuotationStatus.Approved)
            return BackTo(returnUrl, UiText.T("مينفعش ترفع فاتورة لأمر عمل مالوش عرض سعر معتمد."));

        var otherTotal = await _context.Invoices
            .Where(i => i.WorkOrderId == invoice.WorkOrderId && i.Id != invoice.Id && i.Status != InvoiceStatus.Rejected)
            .SumAsync(i => (decimal?)i.Amount) ?? 0;
        var (values, error) = await ValidateAsync(input, invoice.Quotation, otherTotal, excludeInvoiceId: invoice.Id);
        if (error is not null)
            return BackTo(returnUrl, error);

        if (input.File is { Length: > 0 })
        {
            if (!IsImageOrPdf(input.File))
                return BackTo(returnUrl, UiText.T("ملف الفاتورة لازم يكون PDF أو صورة."));
            invoice.ImageUrl = await SaveFileAsync(input.File);
        }
        Apply(invoice, values!);
        invoice.Status = InvoiceStatus.PendingApproval;
        invoice.RejectionReason = null;
        invoice.UpdatedAt = DateTime.UtcNow;

        if (!await TrySaveAsync())
            return BackTo(returnUrl, DuplicateMessage(values!.InvoiceNumber));

        _context.MaintenanceApprovalLogs.Add(Log(invoice, MaintenanceApprovalAction.Resubmitted, null));
        await _context.SaveChangesAsync(CancellationToken.None);

        await _workOrders.NotifyApproversAsync(invoice.WorkOrder,
            $"فاتورة معدّلة بانتظار اعتمادك — أمر عمل #{invoice.WorkOrder.TicketId}");

        TempData["ToastSuccess"] = UiText.T("تم تعديل الفاتورة وإعادة إرسالها للاعتماد.");
        return BackTo(returnUrl, null);
    }

    // ===================== Helpers =====================

    private sealed record InvoiceValues(int SupplierId, string InvoiceNumber, decimal PreTax, decimal Vat, decimal Variance, string? VarianceReason);

    private async Task<(InvoiceValues? Values, string? Error)> ValidateAsync(InvoiceInputModel input, Quotation quotation,
        decimal otherInvoicesTotal, int? excludeInvoiceId)
    {
        var supplier = input.SupplierId.HasValue
            ? await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == input.SupplierId.Value && s.IsActive)
            : null;
        if (supplier is null)
            return (null, UiText.T("لازم تختار المورد."));

        var number = (input.InvoiceNumber ?? string.Empty).Trim();
        if (number.Length == 0)
            return (null, UiText.T("لازم تكتب رقم الفاتورة."));
        if (number.Length > 50)
            return (null, UiText.T("رقم الفاتورة طويل جدًا."));

        if (input.PreTaxAmount is null or <= 0)
            return (null, UiText.T("لازم تكتب المبلغ قبل الضريبة أكبر من صفر."));
        if (input.VatAmount is < 0)
            return (null, UiText.T("الضريبة لازم تكون صفر أو أكثر."));

        if (input.File is { Length: > 0 } && !IsImageOrPdf(input.File))
            return (null, UiText.T("ملف الفاتورة لازم يكون PDF أو صورة."));

        // VAT: editable; empty = the default (rate from settings, 0 for a non-VAT-registered supplier).
        var settings = await _settings.GetAsync();
        var preTax = Math.Round(input.PreTaxAmount.Value, 2, MidpointRounding.AwayFromZero);
        var vat = input.VatAmount.HasValue
            ? Math.Round(input.VatAmount.Value, 2, MidpointRounding.AwayFromZero)
            : supplier.IsVatRegistered ? Math.Round(preTax * settings.VatRatePercent / 100m, 2, MidpointRounding.AwayFromZero) : 0m;

        if (await _context.Invoices.AnyAsync(i => i.SupplierId == supplier.Id && i.InvoiceNumber == number
                && (excludeInvoiceId == null || i.Id != excludeInvoiceId)))
            return (null, DuplicateMessage(number));

        var variance = WorkOrderService.VariancePercent(quotation.Total, otherInvoicesTotal + preTax + vat);
        var reason = string.IsNullOrWhiteSpace(input.VarianceReason) ? null : input.VarianceReason.Trim();
        if (variance > WorkOrderService.VarianceReasonThreshold && reason is null)
            return (null, UiText.T("إجمالي الفواتير أعلى من العرض المعتمد بـ {0} — لازم تكتب سبب الفرق.", MaintenanceText.VarianceText(variance)));
        if (reason is { Length: > 1000 })
            reason = reason[..1000];

        return (new InvoiceValues(supplier.Id, number, preTax, vat, variance, reason), null);
    }

    private static void Apply(Invoice invoice, InvoiceValues v)
    {
        invoice.SupplierId = v.SupplierId;
        invoice.InvoiceNumber = v.InvoiceNumber;
        invoice.PreTaxAmount = v.PreTax;
        invoice.VatAmount = v.Vat;
        invoice.Amount = v.PreTax + v.Vat;
        invoice.VariancePercent = v.Variance;
        invoice.VarianceReason = v.VarianceReason;
    }

    private MaintenanceApprovalLog Log(Invoice invoice, MaintenanceApprovalAction action, string? reason) => new()
    {
        EntityType = MaintenanceApprovalEntity.Invoice,
        EntityId = invoice.Id,
        WorkOrderId = invoice.WorkOrderId,
        Action = action,
        Amount = invoice.Amount,
        Reason = reason,
        ActorUserId = CurrentUserId,
        ActorRole = WorkOrderService.ActorRole(User),
        At = DateTime.UtcNow
    };

    private static bool IsImageOrPdf(IFormFile f) =>
        f.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
        || string.Equals(f.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);

    private async Task<string> SaveFileAsync(IFormFile file)
    {
        await using var stream = file.OpenReadStream();
        return await _fileStorage.SaveAsync(stream, file.FileName, file.ContentType, HttpContext.RequestAborted);
    }

    /// <summary>The unique (supplier, number) index can still fire on a race between two saves — say it nicely.</summary>
    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await _context.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }

    private static string DuplicateMessage(string number) =>
        UiText.T("رقم الفاتورة {0} مسجل بالفعل لنفس المورد — اتأكد من الرقم.", number);

    /// <summary>
    /// Invoices the caller can see: all of them for the full-access roles; otherwise only those of work orders in
    /// the caller's scope (the MaintenanceManager never sees old resolve-form invoices).
    /// </summary>
    private async Task<IQueryable<Invoice>> ScopedInvoicesAsync()
    {
        if (await _branchAccess.HasFullBranchAccessAsync())
            return _context.Invoices.AsQueryable();

        var scopedWorkOrders = await _workOrders.ScopedAsync();
        return _context.Invoices.Where(i => i.WorkOrderId != null && scopedWorkOrders.Any(w => w.Id == i.WorkOrderId));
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
