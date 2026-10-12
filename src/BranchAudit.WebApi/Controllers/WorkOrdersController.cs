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
/// 2026-10-06: Maintenance module («الصيانة»), phase 1 — «أوامر العمل».
///
/// Reading (Index/Details) = Policies.ViewMaintenance (MaintenanceManager, OperationsManager,
/// QualityManager, CEO read-only). Every stage POST = Policies.ManageWorkOrders (MaintenanceManager
/// only) + the work order must be in the caller's scope (IWorkOrderService.ScopedAsync — the
/// MaintenanceManager only reaches work orders on tickets routed to the department it manages) + the
/// stage check of that action. Approving/rejecting a nominated quotation is NOT here — it is
/// MaintenanceApprovalsController (ApproveMaintenanceSpend: OperationsManager or QualityManager, 2026-10-07).
///
/// Phase 1 covers stages 1–5: start assessment → finish assessment (category/asset/priority) →
/// collect quotations + nominate one, or «بدون تكلفة» with the internal technician → (Ops approves) →
/// start execution / waiting-for-parts. Stages 6–8 are shown on the timeline but not actionable.
/// </summary>
[Authorize(Policy = Policies.ViewMaintenance)]
public class WorkOrdersController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IWorkOrderService _workOrders;
    private readonly IMaintenanceSettingsService _settings;
    private readonly IFileStorageService _fileStorage;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationService _authorization;

    public WorkOrdersController(IApplicationDbContext context, IWorkOrderService workOrders,
        IMaintenanceSettingsService settings, IFileStorageService fileStorage,
        UserManager<ApplicationUser> userManager, IAuthorizationService authorization)
    {
        _context = context;
        _workOrders = workOrders;
        _settings = settings;
        _fileStorage = fileStorage;
        _userManager = userManager;
        _authorization = authorization;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
    private string CurrentRole => WorkOrderService.ActorRole(User);

    /// <summary>2026-10-06 (phase 3): the assessment form's explicit «غير مرتبط بأصل» value.</summary>
    public const string NoAssetChoice = "none";

    /// <summary>SLA clock still running (same stages as MaintenanceText.SlaStoppedStages, written out so it translates to plain SQL).</summary>
    private static readonly System.Linq.Expressions.Expression<Func<WorkOrder, bool>> SlaRunning = w =>
        w.Stage != WorkOrderStage.Completion && w.Stage != WorkOrderStage.BranchConfirmation
        && w.Stage != WorkOrderStage.Closure && w.Stage != WorkOrderStage.Closed;

    // ===================== List =====================

    /// <summary>
    /// Filters: stage, branch, priority, overdue. Sorted by priority (Urgent → Low), then the SLA due
    /// time (soonest / most overdue first).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(WorkOrderStage? stage, int? branchId, WorkOrderPriority? priority, bool overdue = false)
    {
        var scoped = await _workOrders.ScopedAsync();
        var now = DateTime.UtcNow;

        var branches = await scoped
            .Select(w => new { w.Ticket.Branch.Id, w.Ticket.Branch.Name, w.Ticket.Branch.NameEn })
            .Distinct()
            .ToListAsync();

        var vm = new WorkOrdersIndexViewModel
        {
            FilterStage = stage,
            FilterBranchId = branchId,
            FilterPriority = priority,
            FilterOverdue = overdue,
            Settings = await _settings.GetAsync(),
            OpenCount = await scoped.CountAsync(w => w.Stage != WorkOrderStage.Closed),
            OverdueCount = await scoped.Where(SlaRunning).CountAsync(w => w.SlaDueAt < now),
            AwaitingApprovalCount = await scoped.CountAsync(w => w.Stage == WorkOrderStage.QuoteApproval),
            InExecutionCount = await scoped.CountAsync(w => w.Stage == WorkOrderStage.Execution),
            Branches = branches
                .Select(b => new MaintenanceOption { Id = b.Id, Name = UiLanguage.Pick(b.Name, b.NameEn) })
                .OrderBy(b => b.Name)
                .ToList()
        };

        var query = scoped;
        if (stage.HasValue)
            query = query.Where(w => w.Stage == stage.Value);
        if (branchId.HasValue)
            query = query.Where(w => w.Ticket.BranchId == branchId.Value);
        if (priority.HasValue)
            query = query.Where(w => w.Priority == priority.Value);
        if (overdue)
            query = query.Where(SlaRunning).Where(w => w.SlaDueAt < now);

        vm.Rows = await query
            .OrderBy(w => w.Priority == WorkOrderPriority.Urgent ? 0
                : w.Priority == WorkOrderPriority.High ? 1
                : w.Priority == WorkOrderPriority.Normal ? 2 : 3)
            .ThenBy(w => w.SlaDueAt)
            .Select(w => new WorkOrderRow
            {
                Id = w.Id,
                TicketId = w.TicketId,
                Title = w.Title,
                BranchName = UiLanguage.IsEnglish && w.Ticket.Branch.NameEn != null ? w.Ticket.Branch.NameEn : w.Ticket.Branch.Name,
                CategoryName = w.Category == null ? null : (UiLanguage.IsEnglish && w.Category.NameEn != null ? w.Category.NameEn : w.Category.Name),
                AssetLabel = w.Asset == null ? null : w.Asset.Code + " · " + w.Asset.Name,
                ExecutorName = w.ExecutorSupplier == null ? null : w.ExecutorSupplier.Name,
                Priority = w.Priority,
                Stage = w.Stage,
                IsWaitingForParts = w.IsWaitingForParts,
                SlaDueAt = w.SlaDueAt,
                CreatedAt = w.CreatedAt,
                LiveQuotationTotal = w.Quotations
                    .Where(q => q.Status == QuotationStatus.Nominated || q.Status == QuotationStatus.Approved)
                    .Select(q => (decimal?)q.Total)
                    .FirstOrDefault(),
                BranchId = w.Ticket.BranchId
            })
            .ToListAsync();

        // 2026-10-06 (phase 2): stage 7 can't happen on a branch with no active BranchManager — flag those rows.
        if (vm.Rows.Any(r => r.Stage is WorkOrderStage.Completion or WorkOrderStage.BranchConfirmation))
        {
            var managed = await _workOrders.BranchIdsWithActiveManagerAsync();
            foreach (var r in vm.Rows.Where(r => r.Stage is WorkOrderStage.Completion or WorkOrderStage.BranchConfirmation))
                r.BranchHasNoManager = !managed.Contains(r.BranchId);
        }

        return View(vm);
    }

    // ===================== Details =====================

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var workOrder = await (await _workOrders.ScopedAsync())
            .Include(w => w.Ticket).ThenInclude(t => t.Branch)
            .Include(w => w.Ticket).ThenInclude(t => t.Attachments)
            .Include(w => w.Category)
            .Include(w => w.Asset)
            .Include(w => w.ExecutorSupplier)
            .Include(w => w.StageLogs)
            .Include(w => w.Quotations).ThenInclude(q => q.Supplier)
            .Include(w => w.Invoices).ThenInclude(i => i.Supplier)
            .AsSplitQuery()
            .FirstOrDefaultAsync(w => w.Id == id);
        if (workOrder is null)
            return NotFound();

        return View(await BuildDetailsAsync(workOrder));
    }

    // ===================== Stage 1 → 2 =====================

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> StartAssessment(int id)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.TicketReceived)
            return Back(id, UiText.T("أمر العمل مش في مرحلة «تذكرة من الفرع»."));

        _workOrders.Move(workOrder, WorkOrderStage.Assessment, CurrentUserId, CurrentRole);
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("بدأ تقييم الصيانة — التذكرة الآن قيد التنفيذ.");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ===================== Stage 2 → 3 =====================

    /// <summary>
    /// Ends the assessment: title, category (required), asset (optional, same branch — checked here),
    /// priority and notes. A priority change recomputes the SLA from the work order's creation time
    /// with the current settings; otherwise the due time it was given stays.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> CompleteAssessment(int id, string? title, int? categoryId, string? assetId,
        WorkOrderPriority priority, string? assessmentNotes)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Assessment)
            return Back(id, UiText.T("أمر العمل مش في مرحلة التقييم."));

        if (string.IsNullOrWhiteSpace(title))
            return Back(id, UiText.T("لازم تكتب عنوان أمر العمل."));
        if (string.IsNullOrWhiteSpace(assessmentNotes))
            return Back(id, UiText.T("لازم تكتب نتيجة التقييم."));
        if (!Enum.IsDefined(priority))
            return Back(id, UiText.T("الأولوية غير صحيحة."));

        var category = categoryId.HasValue
            ? await _context.MaintenanceCategories.FirstOrDefaultAsync(c => c.Id == categoryId.Value && c.IsActive)
            : null;
        if (category is null)
            return Back(id, UiText.T("لازم تختار تصنيف الصيانة."));

        // 2026-10-06 (phase 3): an explicit choice is mandatory — an asset of the ticket's branch, or
        // «غير مرتبط بأصل» (value "none") for work that isn't on a registered asset. Asset numbers depend on it.
        Asset? asset = null;
        if (string.IsNullOrWhiteSpace(assetId))
            return Back(id, UiText.T("لازم تختار الأصل، أو «غير مرتبط بأصل» لو الشغل مش على أصل مسجل."));
        if (assetId != NoAssetChoice)
        {
            // The asset must belong to the ticket's own branch — never trust the posted id alone.
            asset = int.TryParse(assetId, out var parsedAssetId)
                ? await _context.Assets.FirstOrDefaultAsync(a => a.Id == parsedAssetId && a.IsActive && a.BranchId == workOrder.Ticket.BranchId)
                : null;
            if (asset is null)
                return Back(id, UiText.T("الأصل المختار مش تابع لفرع التذكرة."));
        }

        workOrder.Title = title.Trim().Length > 200 ? title.Trim()[..200] : title.Trim();
        workOrder.CategoryId = category.Id;
        workOrder.AssetId = asset?.Id;
        workOrder.AssessmentNotes = assessmentNotes.Trim();
        workOrder.AssessedById = CurrentUserId;
        workOrder.AssessedAt = DateTime.UtcNow;

        if (priority != workOrder.Priority)
        {
            var settings = await _settings.GetAsync();
            workOrder.Priority = priority;
            workOrder.SlaHours = settings.SlaHoursFor(priority);
            workOrder.SlaDueAt = workOrder.CreatedAt.AddHours(workOrder.SlaHours);
        }

        _workOrders.Move(workOrder, WorkOrderStage.Quotation, CurrentUserId, CurrentRole, workOrder.AssessmentNotes);
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حفظ التقييم — أضف عروض الأسعار.");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ===================== Stage 3: quotations =====================

    /// <summary>
    /// Adds a quotation (stage 3 only). VAT = pre-tax × the settings rate for a VAT-registered
    /// supplier, 0 otherwise; Total = pre-tax + VAT. Optional file: image or PDF.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> AddQuotation(int id, int? supplierId, decimal? amount, string? description,
        string? warrantyText, IFormFile? file)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Quotation)
            return Back(id, UiText.T("عروض الأسعار تتضاف في مرحلة «عرض السعر» بس."));

        var supplier = supplierId.HasValue
            ? await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId.Value && s.IsActive)
            : null;
        if (supplier is null)
            return Back(id, UiText.T("لازم تختار المورد."));
        if (amount is null or <= 0)
            return Back(id, UiText.T("لازم تكتب مبلغ عرض السعر (قبل الضريبة) أكبر من صفر."));
        if (string.IsNullOrWhiteSpace(description))
            return Back(id, UiText.T("لازم تكتب وصف عرض السعر."));

        string? fileUrl = null;
        if (file is { Length: > 0 })
        {
            var isImage = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            var isPdf = string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
            if (!isImage && !isPdf)
                return Back(id, UiText.T("مرفق عرض السعر لازم يكون صورة أو PDF."));

            await using var stream = file.OpenReadStream();
            fileUrl = await _fileStorage.SaveAsync(stream, file.FileName, file.ContentType, HttpContext.RequestAborted);
        }

        var settings = await _settings.GetAsync();
        var preTax = Math.Round(amount.Value, 2, MidpointRounding.AwayFromZero);
        var vat = supplier.IsVatRegistered
            ? Math.Round(preTax * settings.VatRatePercent / 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

        _context.Quotations.Add(new Quotation
        {
            WorkOrderId = workOrder.Id,
            SupplierId = supplier.Id,
            Description = description.Trim(),
            PreTaxAmount = preTax,
            VatAmount = vat,
            Total = preTax + vat,
            WarrantyText = string.IsNullOrWhiteSpace(warrantyText) ? null : warrantyText.Trim(),
            FileUrl = fileUrl,
            Status = QuotationStatus.Collected,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = CurrentUserId
        });
        workOrder.UpdatedAt = DateTime.UtcNow;
        workOrder.UpdatedBy = CurrentUserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تمت إضافة عرض السعر.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Nominates one collected quotation and sends it to the Operations Manager (stage 3 → 4). Only one
    /// live quotation per work order (also a filtered unique index). Logged in MaintenanceApprovalLog.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> Nominate(int id, int quotationId)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Quotation)
            return Back(id, UiText.T("الترشيح بيتم في مرحلة «عرض السعر» بس."));

        var quotation = await _context.Quotations.Include(q => q.Supplier)
            .FirstOrDefaultAsync(q => q.Id == quotationId && q.WorkOrderId == workOrder.Id);
        if (quotation is null || quotation.Status != QuotationStatus.Collected)
            return Back(id, UiText.T("عرض السعر ده مش متاح للترشيح."));

        if (await _context.Quotations.AnyAsync(q => q.WorkOrderId == workOrder.Id
                && (q.Status == QuotationStatus.Nominated || q.Status == QuotationStatus.Approved)))
            return Back(id, UiText.T("فيه عرض سعر مرشح أو معتمد بالفعل لأمر العمل ده."));

        var now = DateTime.UtcNow;
        quotation.Status = QuotationStatus.Nominated;
        quotation.NominatedAt = now;
        quotation.UpdatedAt = now;
        quotation.UpdatedBy = CurrentUserId;

        _context.MaintenanceApprovalLogs.Add(new MaintenanceApprovalLog
        {
            EntityType = MaintenanceApprovalEntity.Quotation,
            EntityId = quotation.Id,
            WorkOrderId = workOrder.Id,
            Action = MaintenanceApprovalAction.Nominated,
            Amount = quotation.Total,
            ActorUserId = CurrentUserId,
            ActorRole = CurrentRole,
            At = now
        });
        _workOrders.Move(workOrder, WorkOrderStage.QuoteApproval, CurrentUserId, CurrentRole,
            $"ترشيح عرض {quotation.Supplier.Name}"); // stored → Arabic (rule 11)
        await _context.SaveChangesAsync(CancellationToken.None);

        await _workOrders.NotifyApproversAsync(workOrder,
            $"عرض سعر بانتظار اعتمادك — أمر عمل #{workOrder.TicketId}: {workOrder.Title}");

        TempData["ToastSuccess"] = UiText.T("تم ترشيح عرض السعر وإرساله للاعتماد.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// «بدون تكلفة» (decided 2026-10-06): only with the internal technician, no quotation and no
    /// invoice. Skips stage 4 and goes straight to Execution. Collected quotations become NotSelected.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> MarkNoCost(int id, int? executorSupplierId, string? reason)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Quotation)
            return Back(id, UiText.T("«بدون تكلفة» بيتسجل في مرحلة «عرض السعر» بس."));

        var technician = executorSupplierId.HasValue
            ? await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == executorSupplierId.Value && s.IsActive && s.Kind == SupplierKind.Internal)
            : null;
        if (technician is null)
            return Back(id, UiText.T("«بدون تكلفة» مسموح بس مع فني داخلي — اختار الفني."));

        var collected = await _context.Quotations
            .Where(q => q.WorkOrderId == workOrder.Id && q.Status == QuotationStatus.Collected)
            .ToListAsync();
        foreach (var q in collected)
            q.Status = QuotationStatus.NotSelected;

        workOrder.NoCost = true;
        workOrder.NoCostReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        workOrder.ExecutorSupplierId = technician.Id;

        _workOrders.Move(workOrder, WorkOrderStage.Execution, CurrentUserId, CurrentRole,
            $"بدون تكلفة — {technician.Name}" + (workOrder.NoCostReason is null ? string.Empty : $": {workOrder.NoCostReason}"));
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم تسجيل أمر العمل «بدون تكلفة» — جاهز للتنفيذ.");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ===================== Stage 5: execution =====================

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> StartExecution(int id)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Execution || workOrder.ExecutionStartedAt.HasValue)
            return Back(id, UiText.T("التنفيذ بدأ بالفعل أو أمر العمل مش جاهز للتنفيذ."));

        workOrder.ExecutionStartedAt = DateTime.UtcNow;
        _workOrders.LogInStage(workOrder, CurrentUserId, CurrentRole, "بدء التنفيذ"); // stored → Arabic
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("بدأ التنفيذ.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>«بانتظار قطع غيار» on/off — a flag inside Execution; the SLA keeps running (decided 2026-10-06).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> SetWaitingForParts(int id, bool waiting)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Execution || !workOrder.ExecutionStartedAt.HasValue)
            return Back(id, UiText.T("«بانتظار قطع غيار» متاح بعد بدء التنفيذ بس."));

        if (workOrder.IsWaitingForParts != waiting)
        {
            workOrder.IsWaitingForParts = waiting;
            _workOrders.LogInStage(workOrder, CurrentUserId, CurrentRole,
                waiting ? "بانتظار قطع غيار" : "وصلت قطع الغيار — استكمال التنفيذ");
            await _context.SaveChangesAsync(CancellationToken.None);
        }

        TempData["ToastSuccess"] = waiting ? UiText.T("تم تعليم أمر العمل «بانتظار قطع غيار».") : UiText.T("تم استكمال التنفيذ.");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ===================== Stage 5 → 6 → 7 (phase 2) =====================

    /// <summary>«إنهاء التنفيذ» (5 → 6): the work is done; stops the SLA clock. Photos/invoice come next.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> CompleteExecution(int id)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Execution || !workOrder.ExecutionStartedAt.HasValue)
            return Back(id, UiText.T("لازم يكون التنفيذ بدأ قبل إنهائه."));

        workOrder.ExecutionCompletedAt = DateTime.UtcNow;
        workOrder.IsWaitingForParts = false;
        _workOrders.Move(workOrder, WorkOrderStage.Completion, CurrentUserId, CurrentRole, "إنهاء التنفيذ"); // stored → Arabic
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = workOrder.NoCost
            ? UiText.T("تم إنهاء التنفيذ — ارفع صور «بعد» وأرسل للفرع.")
            : UiText.T("تم إنهاء التنفيذ — ارفع صور «بعد» والفاتورة وأرسل للفرع.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// «بعد» photos — stored as the ticket's Resolution attachments (the existing TicketAttachment pattern +
    /// IFileStorageService), so Tickets/Details shows them as «صور توثيق الحل» to the branch too.
    /// Allowed once execution started and until the work order is sent to the branch.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> UploadAfterPhotos(int id, List<IFormFile>? photos)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (!CanEditAfterPhotos(workOrder))
            return Back(id, UiText.T("صور «بعد» تترفع بعد بدء التنفيذ وقبل الإرسال للفرع."));

        var files = (photos ?? new List<IFormFile>()).Where(f => f.Length > 0).ToList();
        if (files.Count == 0)
            return Back(id, UiText.T("اختار صورة واحدة على الأقل."));
        if (files.Any(f => !f.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)))
            return Back(id, UiText.T("الملفات المرفقة لازم تكون صور فقط."));

        foreach (var file in files)
        {
            await using var stream = file.OpenReadStream();
            var url = await _fileStorage.SaveAsync(stream, file.FileName, file.ContentType, HttpContext.RequestAborted);
            _context.TicketAttachments.Add(new TicketAttachment { TicketId = workOrder.TicketId, FileUrl = url, Purpose = AttachmentPurpose.Resolution });
        }
        workOrder.UpdatedAt = DateTime.UtcNow;
        workOrder.UpdatedBy = CurrentUserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم رفع {0} صورة «بعد».", files.Count);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> RemoveAfterPhoto(int id, int attachmentId)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (!CanEditAfterPhotos(workOrder))
            return Back(id, UiText.T("صور «بعد» تتعدل قبل الإرسال للفرع بس."));

        var attachment = await _context.TicketAttachments.FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.TicketId == workOrder.TicketId && a.Purpose == AttachmentPurpose.Resolution);
        if (attachment is null)
            return Back(id, UiText.T("الصورة مش موجودة."));

        _context.TicketAttachments.Remove(attachment);
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حذف الصورة.");
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// «إرسال للفرع» (6 → 7): needs ≥1 «بعد» photo, and — unless «بدون تكلفة» — at least one invoice that isn't
    /// rejected. The branch must have an active BranchManager (decided 2026-10-06): otherwise stage 7 is blocked
    /// and the OperationsManager + QualityManager are notified. Ticket → Resolved.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageWorkOrders)]
    public async Task<IActionResult> SubmitToBranch(int id)
    {
        var workOrder = await LoadForUpdateAsync(id);
        if (workOrder is null)
            return NotFound();

        if (workOrder.Stage != WorkOrderStage.Completion)
            return Back(id, UiText.T("الإرسال للفرع بيتم بعد «إنهاء التنفيذ» بس."));

        if (!await _context.TicketAttachments.AnyAsync(a => a.TicketId == workOrder.TicketId && a.Purpose == AttachmentPurpose.Resolution))
            return Back(id, UiText.T("لازم ترفع صورة «بعد» واحدة على الأقل قبل الإرسال للفرع."));

        if (!workOrder.NoCost && !await _context.Invoices.AnyAsync(i => i.WorkOrderId == workOrder.Id && i.Status != InvoiceStatus.Rejected))
            return Back(id, UiText.T("لازم ترفع فاتورة الإصلاح قبل الإرسال للفرع (أو يكون أمر العمل «بدون تكلفة»)."));

        if ((await _workOrders.ActiveBranchManagerIdsAsync(workOrder.Ticket.BranchId)).Count == 0)
        {
            await _workOrders.NotifyRoutedAsync(workOrder,
                $"أمر عمل #{workOrder.TicketId} جاهز لتأكيد الفرع، لكن الفرع مالوش مدير فرع نشط — عيّن مدير فرع.", Policies.ValidateTickets); // 2026-10-10: routed up the hierarchy // 2026-10-09: was Ops + QM roles (same people)
            return Back(id, UiText.T("محدش مسؤول عن الفرع ده يقدر يأكد الاستلام. تم تنبيه المسؤول الأعلى لتعيين مسؤول."));
        }

        workOrder.SubmittedToBranchAt = DateTime.UtcNow;
        _workOrders.Move(workOrder, WorkOrderStage.BranchConfirmation, CurrentUserId, CurrentRole, "إرسال للفرع لتأكيد الاستلام", syncTicketStatus: false);
        _workOrders.SetTicketStatus(workOrder.Ticket, TicketStatus.Resolved, CurrentUserId, "تم تنفيذ الصيانة — بانتظار تأكيد استلام الفرع");
        await _context.SaveChangesAsync(CancellationToken.None);

        await _workOrders.NotifyBranchManagersAsync(workOrder,
            $"أعمال صيانة بانتظار تأكيد استلامك — تذكرة #{workOrder.TicketId}: {workOrder.Title}");

        TempData["ToastSuccess"] = UiText.T("تم الإرسال للفرع — بانتظار تأكيد مدير الفرع.");
        return RedirectToAction(nameof(Details), new { id });
    }

    // ===================== «إنشاء أوامر العمل الناقصة» (2026-10-07) =====================

    /// <summary>
    /// One-off repair: tickets routed to the maintenance department (IsMaintenance) before it was flagged,
    /// or re-pointed to it by SQL, have no work order. GET = preview only (nothing is written).
    /// QualityManager + OperationsManager (BackfillWorkOrders) on top of the class's ViewMaintenance.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.BackfillWorkOrders)]
    public async Task<IActionResult> Backfill() => View(await BuildBackfillAsync());

    /// <summary>
    /// Confirm: creates a stage-1 work order (IsBackfilled, SLA from now, log note) for each ticket the
    /// caller saw in the preview that is STILL a candidate — a ticket that got a work order or changed
    /// status in between is skipped. One SaveChangesAsync; the unique TicketId index blocks duplicates.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.BackfillWorkOrders)]
    public async Task<IActionResult> ConfirmBackfill(List<int>? ticketIds)
    {
        var ids = (ticketIds ?? new List<int>()).Distinct().ToList();
        if (ids.Count == 0)
        {
            TempData["ToastError"] = UiText.T("مفيش تذاكر محددة لإنشاء أوامر عمل لها.");
            return RedirectToAction(nameof(Backfill));
        }

        var tickets = await _workOrders.BackfillCandidates()
            .Where(t => ids.Contains(t.Id))
            .ToListAsync();

        var created = new List<WorkOrder>();
        foreach (var ticket in tickets)
            created.Add(await _workOrders.AttachBackfilledAsync(ticket, CurrentUserId, User));
        await _context.SaveChangesAsync(CancellationToken.None);

        foreach (var workOrder in created)
            await _workOrders.NotifyMaintenanceHandlersAsync(workOrder,
                $"تم إنشاء أمر عمل لتذكرة موجودة #{workOrder.TicketId}: {workOrder.Title}. ابدأ التقييم.", CurrentUserId);

        var skipped = ids.Count - created.Count;
        TempData["ToastSuccess"] = skipped == 0
            ? UiText.T("تم إنشاء {0} أمر عمل.", created.Count)
            : UiText.T("تم إنشاء {0} أمر عمل، واتخطت {1} تذكرة لأنها ماعادتش محتاجة أمر عمل.", created.Count, skipped);
        return RedirectToAction(nameof(Backfill));
    }

    private async Task<WorkOrderBackfillViewModel> BuildBackfillAsync()
    {
        var english = UiLanguage.IsEnglish;
        var rows = await _workOrders.BackfillCandidates()
            .OrderBy(t => t.CreatedAt)
            .Select(t => new WorkOrderBackfillRow
            {
                TicketId = t.Id,
                CreatedAt = t.CreatedAt,
                BranchName = english && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name,
                DepartmentName = english && t.AssignedToDepartment!.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment!.Name,
                Status = t.Status,
                Severity = t.Severity,
                Description = t.Description
            })
            .ToListAsync();

        var maintenance = await _context.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.IsMaintenance);
        var settings = await _settings.GetAsync();
        foreach (var row in rows)
            row.SlaHours = settings.SlaHoursFor(WorkOrderService.PriorityFromSeverity(row.Severity));

        return new WorkOrderBackfillViewModel
        {
            Rows = rows,
            MaintenanceDepartmentName = maintenance is null ? null : UiLanguage.Pick(maintenance.Name, maintenance.NameEn),
            MaintenanceDepartmentActive = maintenance?.IsActive ?? false
        };
    }

    private static bool CanEditAfterPhotos(WorkOrder w) =>
        (w.Stage == WorkOrderStage.Execution && w.ExecutionStartedAt.HasValue) || w.Stage == WorkOrderStage.Completion;

    // ===================== Helpers =====================

    /// <summary>A work order in the caller's scope, tracked, with its ticket (needed by IWorkOrderService.Move).</summary>
    private async Task<WorkOrder?> LoadForUpdateAsync(int id) =>
        await (await _workOrders.ScopedAsync())
            .Include(w => w.Ticket)
            .FirstOrDefaultAsync(w => w.Id == id);

    private IActionResult Back(int id, string error)
    {
        TempData["ToastError"] = error;
        return RedirectToAction(nameof(Details), new { id });
    }

    private async Task<WorkOrderDetailsViewModel> BuildDetailsAsync(WorkOrder w)
    {
        var settings = await _settings.GetAsync();
        var canManage = (await _authorization.AuthorizeAsync(User, Policies.ManageWorkOrders)).Succeeded;
        var canApprove = (await _authorization.AuthorizeAsync(User, Policies.ApproveMaintenanceSpend)).Succeeded;

        // 2026-10-07: the ticket's status log — the MaintenanceManager no longer has ticket pages.
        var ticketLogs = await _context.TicketStatusLogs.AsNoTracking()
            .Where(l => l.TicketId == w.TicketId)
            .OrderBy(l => l.ChangedAt).ThenBy(l => l.Id)
            .ToListAsync();

        var userIds = w.StageLogs.Select(l => l.ActorUserId)
            .Append(w.Ticket.CreatedById)
            .Concat(ticketLogs.Where(l => l.ChangedById != null).Select(l => l.ChangedById!))
            .Concat(w.Quotations.Where(q => q.DecidedById != null).Select(q => q.DecidedById!))
            .Concat(new[] { w.BranchConfirmedById, w.ClosedById }.Where(x => x != null).Select(x => x!))
            .Distinct()
            .ToList();
        var names = await _userManager.Users
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName);
        string NameOf(string? id) => id is not null && names.TryGetValue(id, out var n) ? n : UiText.T("غير معروف");

        var reporterLog = w.StageLogs.Where(l => l.FromStage == null).OrderBy(l => l.At).FirstOrDefault();
        // 2026-10-07: «البلاغ» role = the ticket creator's own role (a backfilled work order's first log is the
        // QM/Ops who ran the backfill, not the reporter); the creation log is only the fallback.
        var reporter = string.IsNullOrEmpty(w.Ticket.CreatedById) ? null : await _userManager.FindByIdAsync(w.Ticket.CreatedById);
        // 2026-10-09 (positions plan, phase 2): the reporter's position name (stored ActorRole only as fallback).
        var reporterLabel = reporter is null ? null : await PositionLabels.ForUserAsync(_context, _userManager, reporter);
        reporterLabel ??= string.IsNullOrEmpty(reporterLog?.ActorRole) ? null : MaintenanceText.RoleLabel(reporterLog!.ActorRole);

        var vm = new WorkOrderDetailsViewModel
        {
            Id = w.Id,
            TicketId = w.TicketId,
            Title = w.Title,
            BranchId = w.Ticket.BranchId,
            BranchName = UiLanguage.Pick(w.Ticket.Branch.Name, w.Ticket.Branch.NameEn),
            TicketDescription = w.Ticket.Description,
            TicketCreatedAt = w.Ticket.CreatedAt,
            TicketStatus = w.Ticket.Status,
            TicketSeverity = w.Ticket.Severity,
            TicketDueDate = w.Ticket.DueDate,
            TicketLog = ticketLogs.Select(l => new WorkOrderTicketLogRow
            {
                Status = l.Status,
                ChangedAt = l.ChangedAt,
                ChangedByName = NameOf(l.ChangedById),
                Notes = l.Notes
            }).ToList(),
            CanViewTicket = (await _authorization.AuthorizeAsync(User, Policies.ViewTickets)).Succeeded,
            Priority = w.Priority,
            Stage = w.Stage,
            IsWaitingForParts = w.IsWaitingForParts,
            IsBackfilled = w.IsBackfilled,
            SlaDueAt = w.SlaDueAt,
            SlaHours = w.SlaHours,
            CreatedAt = w.CreatedAt,
            CategoryId = w.CategoryId,
            CategoryName = w.Category is null ? null : UiLanguage.Pick(w.Category.Name, w.Category.NameEn),
            AssetId = w.AssetId,
            AssetLabel = w.Asset is null ? null : $"{w.Asset.Code} · {w.Asset.Name}",
            ExecutorName = w.ExecutorSupplier?.Name,
            ReporterName = NameOf(w.Ticket.CreatedById),
            ReporterRole = reporterLabel,
            AssessmentNotes = w.AssessmentNotes,
            NoCost = w.NoCost,
            NoCostReason = w.NoCostReason,
            ExecutionStartedAt = w.ExecutionStartedAt,
            BeforePhotos = w.Ticket.Attachments
                .Where(a => a.Purpose == AttachmentPurpose.Creation)
                .Select(a => a.FileUrl)
                .ToList(),
            Quotations = w.Quotations
                .OrderBy(q => q.Status == QuotationStatus.Approved ? 0
                    : q.Status == QuotationStatus.Nominated ? 1
                    : q.Status == QuotationStatus.Collected ? 2 : 3)
                .ThenBy(q => q.CreatedAt)
                .Select(q => new QuotationRow
                {
                    Id = q.Id,
                    SupplierName = q.Supplier.Name,
                    SupplierKind = q.Supplier.Kind,
                    Description = q.Description,
                    PreTaxAmount = q.PreTaxAmount,
                    VatAmount = q.VatAmount,
                    Total = q.Total,
                    WarrantyText = q.WarrantyText,
                    FileUrl = q.FileUrl,
                    Status = q.Status,
                    DecisionReason = q.DecisionReason,
                    CreatedAt = q.CreatedAt
                })
                .ToList(),
            CanManage = canManage,
            CanApprove = canApprove,
            CanMarkPaid = (await _authorization.AuthorizeAsync(User, Policies.ManageMaintenanceFinance)).Succeeded,
            Settings = settings
        };

        vm.Timeline = BuildTimeline(w, NameOf, settings);

        // ---- Phase 2: after photos, invoices, branch confirmation, closure ----
        var approvedQuotation = w.Quotations.FirstOrDefault(q => q.Status == QuotationStatus.Approved);
        var liveInvoices = w.Invoices.Where(i => i.Status != InvoiceStatus.Rejected).ToList();
        vm.AfterPhotos = w.Ticket.Attachments
            .Where(a => a.Purpose == AttachmentPurpose.Resolution)
            .Select(a => new MaintenanceAttachment { Id = a.Id, Url = a.FileUrl })
            .ToList();
        vm.Invoices = w.Invoices
            .OrderBy(i => i.CreatedAt)
            .Select(i => new WorkOrderInvoiceRow
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                SupplierName = i.Supplier?.Name,
                PreTaxAmount = i.PreTaxAmount,
                VatAmount = i.VatAmount,
                Total = i.Amount,
                Status = i.Status,
                VariancePercent = i.VariancePercent,
                VarianceReason = i.VarianceReason,
                RejectionReason = i.RejectionReason,
                FileUrl = i.ImageUrl,
                CreatedAt = i.CreatedAt
            })
            .ToList();
        // 2026-10-07: «اعتمده/رفضه: {name} · {role}» — the role lives only in MaintenanceApprovalLog.
        var quotationDecisions = await _workOrders.GetDecisionsAsync(MaintenanceApprovalEntity.Quotation, vm.Quotations.Select(q => q.Id).ToList());
        foreach (var q in vm.Quotations)
            q.Decision = quotationDecisions.GetValueOrDefault(q.Id);
        var invoiceDecisions = await _workOrders.GetDecisionsAsync(MaintenanceApprovalEntity.Invoice, vm.Invoices.Select(i => i.Id).ToList());
        foreach (var i in vm.Invoices)
            i.Decision = invoiceDecisions.GetValueOrDefault(i.Id);
        vm.ApprovedQuotationTotal = approvedQuotation?.Total;
        vm.InvoicesTotal = liveInvoices.Sum(i => i.Amount);
        vm.VariancePercent = approvedQuotation is not null && liveInvoices.Count > 0
            ? WorkOrderService.VariancePercent(approvedQuotation.Total, vm.InvoicesTotal)
            : null;
        vm.InvoicesAllowClosing = WorkOrderService.InvoicesAllowClosing(w, w.Invoices.ToList());
        vm.CanEditAfterPhotos = canManage && CanEditAfterPhotos(w);
        vm.CanUploadInvoice = canManage && w.Stage == WorkOrderStage.Completion && !w.NoCost && approvedQuotation is not null;
        vm.CanValidate = (await _authorization.AuthorizeAsync(User, Policies.ValidateTickets)).Succeeded;
        vm.BranchHasNoManager = w.Stage is WorkOrderStage.Completion or WorkOrderStage.BranchConfirmation
            && (await _workOrders.ActiveBranchManagerIdsAsync(w.Ticket.BranchId)).Count == 0;
        vm.ExecutionCompletedAt = w.ExecutionCompletedAt;
        vm.SubmittedToBranchAt = w.SubmittedToBranchAt;
        vm.BranchConfirmedAt = w.BranchConfirmedAt;
        vm.BranchConfirmedByName = w.BranchConfirmedById is null ? null : NameOf(w.BranchConfirmedById);
        vm.BranchRejectedAt = w.BranchRejectedAt;
        vm.BranchRejectionReason = w.BranchRejectionReason;
        vm.ClosedAt = w.ClosedAt;
        vm.ClosedByName = w.ClosedById is null ? null : NameOf(w.ClosedById);
        vm.ClosedByRole = w.ClosedByRole is null ? null : MaintenanceText.RoleLabel(w.ClosedByRole);

        if (canManage)
        {
            vm.Categories = await _context.MaintenanceCategories
                .Where(c => c.IsActive || c.Id == w.CategoryId)
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new MaintenanceOption { Id = c.Id, Name = UiLanguage.IsEnglish && c.NameEn != null ? c.NameEn : c.Name })
                .ToListAsync();
            vm.BranchAssets = await _context.Assets
                .Where(a => a.BranchId == w.Ticket.BranchId && (a.IsActive || a.Id == w.AssetId))
                .OrderBy(a => a.Code)
                .Select(a => new MaintenanceOption { Id = a.Id, Name = a.Code + " · " + a.Name })
                .ToListAsync();
            var suppliers = await _context.Suppliers
                .Where(s => s.IsActive)
                .OrderBy(s => s.Kind).ThenBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, s.Kind })
                .ToListAsync();
            vm.Suppliers = suppliers.Select(s => new MaintenanceOption { Id = s.Id, Name = s.Name }).ToList();
            vm.InternalSuppliers = suppliers.Where(s => s.Kind == SupplierKind.Internal)
                .Select(s => new MaintenanceOption { Id = s.Id, Name = s.Name }).ToList();
        }

        return vm;
    }

    /// <summary>
    /// The 8-dot timeline. Done stages show who finished them (the log that left the stage), the
    /// current stage who started it; stage 3 shows the quotation count, stage 4 the approved amount,
    /// and a «بدون تكلفة» order shows stage 4 as skipped. Stages 6–8 stay plain (phase 2).
    /// </summary>
    private static List<WorkOrderTimelineItem> BuildTimeline(WorkOrder w, Func<string?, string> nameOf, MaintenanceSettings settings)
    {
        var logs = w.StageLogs.OrderBy(l => l.At).ThenBy(l => l.Id).ToList();
        var items = new List<WorkOrderTimelineItem>();

        foreach (var stage in MaintenanceText.TimelineStages)
        {
            var item = new WorkOrderTimelineItem
            {
                Number = (int)stage + 1,
                Stage = stage,
                Label = MaintenanceText.StageLabel(stage),
                State = w.Stage == WorkOrderStage.Closed || stage < w.Stage ? TimelineState.Done
                    : stage == w.Stage ? TimelineState.Current
                    : TimelineState.Pending
            };

            if (stage == WorkOrderStage.QuoteApproval && w.NoCost && item.State == TimelineState.Done)
            {
                item.State = TimelineState.Skipped;
                item.Meta = UiText.T("تم التخطي — بدون تكلفة");
            }
            else if (item.State == TimelineState.Done)
            {
                var left = logs.LastOrDefault(l => l.FromStage == stage && l.ToStage != stage)
                           ?? logs.LastOrDefault(l => l.ToStage == stage);
                var who = left is null ? null : $"{nameOf(left.ActorUserId)} · {MaintenanceText.When(left.At)}";

                item.Meta = stage switch
                {
                    WorkOrderStage.Quotation => UiText.T("{0} عروض", w.Quotations.Count) + (who is null ? null : " · " + who),
                    WorkOrderStage.QuoteApproval when w.Quotations.FirstOrDefault(q => q.Status == QuotationStatus.Approved) is { } approved
                        => $"{MaintenanceText.Money(approved.Total, settings)} · {who}",
                    _ => who
                };
            }
            else if (item.State == TimelineState.Current)
            {
                var entered = logs.LastOrDefault(l => l.ToStage == stage && l.FromStage != stage);
                item.Meta = entered is null ? null : $"{nameOf(entered.ActorUserId)} · {MaintenanceText.When(entered.At)}";
            }

            items.Add(item);
        }

        return items;
    }
}
