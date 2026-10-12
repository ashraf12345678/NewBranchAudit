using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.Application.Visits.Commands.CancelVisit;
using BranchAudit.Application.Visits.Commands.VisitGroups;
using BranchAudit.Application.Common.Exceptions;
using MediatR;
using BranchAudit.WebApi.Localization;
using BranchAudit.Application.Common.Services;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Visits — the entry point of the audit process (2026-09-19, superseding the earlier
/// same-day "ScheduledVisit as a side-tracking table" design). Was ScheduledVisitsController;
/// renamed once VisitsController (the audit-submission flow) was itself renamed to
/// AuditsController, freeing up "Visit"/"Visits" for this, the more literal fit — an admin
/// schedules a Supervisor to visit a Branch using a specific AuditTemplate on a specific date,
/// and the Supervisor can now ONLY start an audit through one of their own, due, not-yet-
/// completed Visits (see AuditsController.Create and SubmitAuditCommandHandler).
///
/// SupervisorBranch is no longer consulted anywhere in this controller — an admin may assign
/// ANY active supervisor to ANY active branch, using ANY active template, no restriction.
/// </summary>
public class VisitsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IVisitRecurrenceService _visitTopUp;

    private readonly INotificationService _notifications;
    private readonly ISender _mediator;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;

    public VisitsController(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IVisitRecurrenceService visitTopUp, INotificationService notifications, ISender mediator, IAuthorizationService authorization,
        IOrgScopeService scope)
    {
        _authorization = authorization;
        _scope = scope;
        _mediator = mediator;
        _notifications = notifications;
        _context = context;
        _userManager = userManager;
        _visitTopUp = visitTopUp;
    }

    /// <summary>
    /// 2026-10-01: every (not cancelled) visit, newest first — list view (KPIs, status tabs, GET
    /// filters, 25 per page) or, with ?view=calendar&amp;month=yyyy-MM, a month grid with the same
    /// KPIs/filters. All query logic: Services/VisitListQuery. (Replaced the one-row-per-supervisor
    /// table.) Not to be confused with Calendar below — that's the Supervisor's own calendar.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Index([FromQuery] VisitListFilter filter)
    {
        await _visitTopUp.TopUpRecurringVisitsAsync();

        var vm = await LoadIndexViewModelAsync(filter);
        return View(vm);
    }

    /// <summary>2026-10-01: "تصدير" — the current filtered list (all pages) as CSV, UTF-8 with BOM.</summary>
    [HttpGet]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Export([FromQuery] VisitListFilter filter)
    {
        var csv = await VisitListQuery.BuildCsvAsync(_context, _userManager, filter, HttpContext.RequestAborted,
            await _scope.ScopeAsync(User, Policies.ManageVisits)); // 2026-10-10: ManageVisits scope
        var fileName = UiText.T("الزيارات - {0}.csv", AppClock.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        return File(csv, "text/csv; charset=utf-8", fileName);
    }

    /// <summary>
    /// 2026-10-09: «تفاصيل الزيارة» — one visit for the admin side (the «تفاصيل الزيارة» button on
    /// Index): number, data, report link, the tickets its audit generated and, while the TEMPORARY
    /// «إعادة الزيارة» exists, whether it can be revisited now and why not (AuditRevisitRules — the
    /// same checks AuditsController.Revisit runs). Not Details: that one is the Supervisor's own page.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Info(int id)
    {
        var visit = await _context.Visits
            .AsNoTracking()
            .Include(v => v.Branch)
            .Include(v => v.Template)
            .FirstOrDefaultAsync(v => v.Id == id);
        if (visit is null)
            return NotFound();
        if (!await VisitInScopeAsync(visit.BranchId, visit.SupervisorId)) // 2026-10-10: ManageVisits scope
            return NotFound();

        var supervisor = await _userManager.FindByIdAsync(visit.SupervisorId);
        var audit = visit.AuditId.HasValue
            ? await _context.Audits.AsNoTracking()
                .Where(a => a.Id == visit.AuditId.Value)
                .Select(a => new { a.Id, a.SupervisorId, a.TotalScore, a.SubmittedAt })
                .FirstOrDefaultAsync()
            : null;

        var vm = new VisitInfoViewModel
        {
            VisitId = visit.Id,
            BranchName = UiLanguage.Pick(visit.Branch.Name, visit.Branch.NameEn),
            SupervisorName = supervisor?.FullName ?? "—",
            TemplateName = UiLanguage.Pick(visit.Template.Name, visit.Template.NameEn),
            ScheduledDate = visit.ScheduledDate,
            RecurrenceType = visit.RecurrenceType.ToString(),
            IsCancelled = visit.IsCancelled,
            Status = visit.IsCancelled ? null : VisitQueries.StatusOf(visit.IsCompleted, visit.ScheduledDate, AppClock.Today),
            AuditId = audit?.Id,
            Score = audit?.TotalScore,
            SubmittedAt = audit?.SubmittedAt,
            VisitGroupId = visit.VisitGroupId,
            ViewerCanRevisit = (await _authorization.AuthorizeAsync(User, Policies.RevisitAnyVisit)).Succeeded
        };

        if (audit is not null)
        {
            var tickets = await _context.Tickets.AsNoTracking()
                .Where(t => t.SourceAuditAnswer != null && t.SourceAuditAnswer.AuditId == audit.Id)
                .OrderBy(t => t.Id)
                .Select(t => new
                {
                    t.Id,
                    TypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                    t.Status,
                    t.Severity,
                    Attachments = t.Attachments.Count(),
                    Invoices = t.Invoices.Count(),
                    WorkOrder = _context.WorkOrders.Where(w => w.TicketId == t.Id)
                        .Select(w => new { w.Stage, Quotations = w.Quotations.Count() })
                        .FirstOrDefault()
                })
                .ToListAsync();

            var blocking = await AuditRevisitRules.BlockingTicketIdsAsync(_context, audit.Id);

            vm.Tickets = tickets.Select(t =>
            {
                var reasons = new List<string>();
                if (t.Status != TicketStatus.Open)
                    reasons.Add(UiText.T("حالتها اتغيرت إلى «{0}»", MaintenanceText.TicketStatusLabel(t.Status)));
                if (t.Attachments > 0)
                    reasons.Add(UiText.T("عليها {0} مرفق", t.Attachments));
                if (t.Invoices > 0)
                    reasons.Add(UiText.T("عليها {0} فاتورة", t.Invoices));
                if (t.WorkOrder is not null && t.WorkOrder.Stage != WorkOrderStage.TicketReceived)
                    reasons.Add(UiText.T("أمر العمل وصل لمرحلة «{0}»", MaintenanceText.StageLabel(t.WorkOrder.Stage)));
                if (t.WorkOrder is not null && t.WorkOrder.Quotations > 0)
                    reasons.Add(UiText.T("على أمر العمل {0} عرض سعر", t.WorkOrder.Quotations));

                return new VisitInfoTicketRow
                {
                    Id = t.Id,
                    TypeName = t.TypeName,
                    StatusLabel = MaintenanceText.TicketStatusLabel(t.Status),
                    SeverityLabel = MaintenanceText.SeverityLabel(t.Severity),
                    WorkOrderStageLabel = t.WorkOrder is null ? null : MaintenanceText.StageLabel(t.WorkOrder.Stage),
                    BlocksRevisit = blocking.Contains(t.Id),
                    BlockReasons = reasons
                };
            }).ToList();

            // 2026-10-09 — TEMPORARY «إعادة الزيارة»: same order of checks as AuditsController.LoadRevisitAsync.
            if (!visit.IsCancelled && visit.IsCompleted)
            {
                if (!await AuditRevisitRules.IsEnabledAsync(_context))
                {
                    vm.RevisitSwitchOff = true;
                    vm.RevisitBlockedReason = UiText.T("خاصية «إعادة الزيارة» مقفولة — شغّلها من كارت «إعادة الزيارة (مؤقت)» في لوحة الإدارة.");
                }
                else if (audit.SupervisorId != visit.SupervisorId)
                    vm.RevisitBlockedReason = UiText.T("الزيارة اتنقلت لمشرف تاني بعد تنفيذها، فالتقرير مش باسم مشرف الزيارة الحالي.");
                else if (blocking.Count > 0)
                    vm.RevisitBlockedReason = UiText.T("تم بدء العمل على {0} من التذاكر الناتجة عنها — موضّحة في الجدول تحت.", blocking.Count);
                else
                    vm.RevisitAllowed = true;
            }
        }

        return View(vm);
    }

    /// <summary>
    /// 2026-10-01: "حذف" = soft cancel. All rules (completed visits are rejected, "this and all
    /// following" stops the series, one notification) live in CancelVisitCommandHandler; this only
    /// enforces the policy + antiforgery and goes back to the same filtered list.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Cancel(int id, CancelVisitScope scope, string? returnUrl)
    {
        if (await _context.Visits.Where(v => v.Id == id).Select(v => new { v.BranchId, v.SupervisorId }).FirstOrDefaultAsync() is { } toCancel
            && !await VisitInScopeAsync(toCancel.BranchId, toCancel.SupervisorId)) // 2026-10-10: ManageVisits scope
            return NotFound();
        try
        {
            var result = await _mediator.Send(new CancelVisitCommand { VisitId = id, Scope = scope });
            TempData["ToastSuccess"] = result.CancelledCount > 1
                ? UiText.T("تم حذف {0} زيارات.", result.CancelledCount)
                : UiText.T("تم حذف الزيارة.");
        }
        catch (ValidationAppException ex)
        {
            TempData["ToastError"] = string.Join(" ", ex.Errors.SelectMany(e => e.Value).Select(m => UiText.T(m)));
        }

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Create(string supervisorId, int branchId, int templateId, DateOnly scheduledDate, RecurrenceType recurrenceType, string? returnUrl,
        bool isGroup = false, List<VisitGroupRowInput>? rows = null)
    {
        rows ??= new();

        // 2026-10-01: the form is a modal on Index now — on any error, re-render Index with the
        // modal open, the posted values and the error (default list filters).
        async Task<IActionResult> Fail(params string[] errors)
        {
            var failed = await LoadIndexViewModelAsync(new VisitListFilter());
            failed.ErrorMessages.AddRange(errors);
            failed.OpenCreateModal = true;
            failed.CreateInput = new VisitCreateInput
            {
                SupervisorId = supervisorId,
                BranchId = branchId == 0 ? null : branchId,
                TemplateId = templateId == 0 ? null : templateId,
                ScheduledDate = scheduledDate == default ? null : scheduledDate,
                RecurrenceType = recurrenceType.ToString(),
                IsGroup = isGroup,
                Rows = rows
            };
            ViewData["CreateReturnUrl"] = returnUrl;
            return View(nameof(Index), failed);
        }

        if (scheduledDate == default)
            return await Fail(UiText.T("لازم تختار التاريخ."));

        // 2026-10-09: «زيارة مجمّعة» — rows «القالب ← المفتش». The supervisor-role check needs Identity, so
        // it stays here; every other rule (≥ 2 rows, no template twice, active branch/templates) is enforced by
        // CreateVisitGroupCommand's validator and handler.
        if (isGroup)
        {
            var groupRows = rows
                .Select(r => new VisitGroupRow(r.TemplateId ?? 0, r.SupervisorId ?? string.Empty))
                .ToList();
            foreach (var rowSupervisorId in groupRows.Select(r => r.SupervisorId).Where(id => id.Length > 0).Distinct())
            {
                var rowSupervisor = await _userManager.FindByIdAsync(rowSupervisorId);
                if (rowSupervisor is null || !await PermissionHolders.UserAsync(_context, _userManager, rowSupervisor, Policies.SubmitVisits))
                    return await Fail(UiText.T("المشرف المحدد غير صالح."));
            }

            try
            {
                var groupId = await _mediator.Send(new CreateVisitGroupCommand
                {
                    BranchId = branchId,
                    ScheduledDate = scheduledDate,
                    RecurrenceType = recurrenceType,
                    Rows = groupRows
                });
                TempData["ToastSuccess"] = UiText.T("تم إنشاء الزيارة المجمّعة بنجاح.");
                return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Details", "VisitGroups", new { id = groupId });
            }
            catch (ValidationAppException ex)
            {
                return await Fail(ex.Errors.SelectMany(e => e.Value).Select(m => UiText.T(m)).Distinct().ToArray());
            }
        }

        if (string.IsNullOrWhiteSpace(supervisorId))
        {
            return await Fail(UiText.T("لازم تختار مشرف."));
        }

        var supervisor = await _userManager.FindByIdAsync(supervisorId);
        if (supervisor is null || !await PermissionHolders.UserAsync(_context, _userManager, supervisor, Policies.SubmitVisits))
        {
            return await Fail(UiText.T("المشرف المحدد غير صالح."));
        }

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId && b.IsActive);
        if (branch is null)
        {
            return await Fail(UiText.T("الفرع المحدد غير صالح أو غير نشط."));
        }

        var template = await _context.AuditTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive);
        if (template is null)
        {
            return await Fail(UiText.T("القالب المحدد غير صالح أو غير نشط."));
        }

        var createdByUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

        var firstVisit = new Visit
        {
            SupervisorId = supervisorId,
            BranchId = branchId,
            TemplateId = templateId,
            ScheduledDate = scheduledDate,
            CreatedByUserId = createdByUserId,
            RecurrenceType = recurrenceType,
            IsCompleted = false
        };

        if (recurrenceType != RecurrenceType.None)
        {
            // أول دفعة: تقريبًا آخر 3 شهور قدام بداية من تاريخ الزيارة الأولى، كلها بنفس
            // RecurrenceGroupId. الدفعات الجاية بتتولد تلقائيًا لاحقًا — انظر
            // IVisitRecurrenceService.TopUpRecurringVisitsAsync و SubmitAuditCommandHandler.
            var groupId = Guid.NewGuid();
            firstVisit.RecurrenceGroupId = groupId;
            _context.Visits.Add(firstVisit);

            var moreDates = VisitRecurrenceGenerator.GenerateOccurrences(scheduledDate, scheduledDate.AddMonths(3), recurrenceType);
            foreach (var d in moreDates)
            {
                _context.Visits.Add(new Visit
                {
                    SupervisorId = supervisorId,
                    BranchId = branchId,
                    TemplateId = templateId,
                    ScheduledDate = d,
                    CreatedByUserId = createdByUserId,
                    RecurrenceType = recurrenceType,
                    RecurrenceGroupId = groupId,
                    IsCompleted = false
                });
            }
        }
        else
        {
            _context.Visits.Add(firstVisit);
        }

        await _context.SaveChangesAsync(CancellationToken.None);

        // 2026-09-26: one notification per scheduling action (not one per generated occurrence of
        // a recurring group), pointing at the first visit.
        var recurrenceText = recurrenceType switch
        {
            RecurrenceType.Weekly => " (متكررة أسبوعيًا)",
            RecurrenceType.Monthly => " (متكررة شهريًا)",
            _ => string.Empty
        };
        await _notifications.NotifyAsync(supervisorId,
            $"تم جدولة زيارة لك: فرع {branch.Name} — {template.Name} — بتاريخ {scheduledDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}{recurrenceText}",
            NotificationEntityType.Visit, firstVisit.Id);

        TempData["ToastSuccess"] = UiText.T("تم إنشاء الزيارة بنجاح.");
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// Edit an existing, not-yet-completed Visit — date, supervisor, branch, or template (2026-
    /// 09-19, "the supervisor can't make it that day"). Rejects a completed visit with an error
    /// rather than silently hiding the form, since IsCompleted means an Audit already exists for
    /// it — editing the branch/date afterward would desync the visit from the audit it produced.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Edit(int id)
    {
        var visit = await _context.Visits.FirstOrDefaultAsync(v => v.Id == id);
        if (visit is null)
            return NotFound();
        if (!await VisitInScopeAsync(visit.BranchId, visit.SupervisorId)) // 2026-10-10: ManageVisits scope
            return NotFound();

        // 2026-10-01: a cancelled visit stays cancelled — it can no longer be edited.
        if (visit.IsCancelled)
        {
            TempData["ToastError"] = UiText.T("تم إلغاء هذه الزيارة.");
            return RedirectToAction(nameof(Index));
        }

        // 2026-10-09: a part of a «زيارة مجمّعة» is edited from the group page («تأجيل الجزء الناقص»).
        if (visit.VisitGroupId is int partGroupId)
            return RedirectToAction("Details", "VisitGroups", new { id = partGroupId });

        if (visit.IsCompleted)
        {
            TempData["ToastError"] = UiText.T("لا يمكن تعديل زيارة تم تنفيذها بالفعل.");
            return RedirectToAction(nameof(Index));
        }

        var vm = await LoadEditViewModelAsync(visit);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Update(int id, string supervisorId, int branchId, int templateId, DateOnly scheduledDate)
    {
        var visit = await _context.Visits.FirstOrDefaultAsync(v => v.Id == id);
        if (visit is null)
            return NotFound();
        if (!await VisitInScopeAsync(visit.BranchId, visit.SupervisorId)) // 2026-10-10: ManageVisits scope
            return NotFound();

        // 2026-10-01: a cancelled visit stays cancelled — it can no longer be edited.
        if (visit.IsCancelled)
        {
            TempData["ToastError"] = UiText.T("تم إلغاء هذه الزيارة.");
            return RedirectToAction(nameof(Index));
        }

        // 2026-10-09: a part of a «زيارة مجمّعة» is edited from the group page («تأجيل الجزء الناقص»).
        if (visit.VisitGroupId is int partGroupId)
            return RedirectToAction("Details", "VisitGroups", new { id = partGroupId });

        if (visit.IsCompleted)
        {
            TempData["ToastError"] = UiText.T("لا يمكن تعديل زيارة تم تنفيذها بالفعل.");
            return RedirectToAction(nameof(Index));
        }

        var supervisor = await _userManager.FindByIdAsync(supervisorId);
        if (supervisor is null || !await PermissionHolders.UserAsync(_context, _userManager, supervisor, Policies.SubmitVisits))
        {
            var vm = await LoadEditViewModelAsync(visit);
            vm.ErrorMessages.Add(UiText.T("المشرف المحدد غير صالح."));
            return View(nameof(Edit), vm);
        }

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId && b.IsActive);
        if (branch is null)
        {
            var vm = await LoadEditViewModelAsync(visit);
            vm.ErrorMessages.Add(UiText.T("الفرع المحدد غير صالح أو غير نشط."));
            return View(nameof(Edit), vm);
        }

        // 2026-09-19: القالب الحالي للزيارة مسموح يفضل حتى لو اتحذف (soft delete) — من غير كده
        // تعديل أي حاجة تانية (تاريخ/مشرف) في زيارة معلقة على قالب محذوف كان هيفشل.
        var template = await _context.AuditTemplates.FirstOrDefaultAsync(
            t => t.Id == templateId && (t.IsActive || t.Id == visit.TemplateId));
        if (template is null)
        {
            var vm = await LoadEditViewModelAsync(visit);
            vm.ErrorMessages.Add(UiText.T("القالب المحدد غير صالح أو غير نشط."));
            return View(nameof(Edit), vm);
        }

        var previousSupervisorId = visit.SupervisorId;
        var previousDate = visit.ScheduledDate;

        visit.SupervisorId = supervisorId;
        visit.BranchId = branchId;
        visit.TemplateId = templateId;
        visit.ScheduledDate = scheduledDate;

        await _context.SaveChangesAsync(CancellationToken.None);

        // 2026-09-26: the visit was (re)scheduled for this supervisor — notify them when it is newly
        // theirs or its date moved. Branch/template-only edits don't notify.
        if (previousSupervisorId != supervisorId)
            await _notifications.NotifyAsync(supervisorId,
                $"تم تعيين زيارة لك: فرع {branch.Name} — {template.Name} — بتاريخ {scheduledDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}",
                NotificationEntityType.Visit, visit.Id);
        else if (previousDate != scheduledDate)
            await _notifications.NotifyAsync(supervisorId,
                $"تم تغيير موعد زيارتك لفرع {branch.Name} إلى {scheduledDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}",
                NotificationEntityType.Visit, visit.Id);

        TempData["ToastSuccess"] = UiText.T("تم تعديل الزيارة بنجاح.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Supervisor's own full visit list — the only way in to AuditsController.Create
    /// now (a "start audit" link per due visit). Reuses Policies.SubmitVisits, same as before.</summary>
    [HttpGet]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> Calendar()
    {
        await _visitTopUp.TopUpRecurringVisitsAsync();

        var supervisorId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

        var visits = await _context.Visits
            .Include(v => v.Branch)
            .Include(v => v.Template)
            .NotCancelled()
            .Where(v => v.SupervisorId == supervisorId)
            .OrderBy(v => v.ScheduledDate)
            .Select(v => new ScheduledVisitRow
            {
                Id = v.Id,
                BranchId = v.BranchId,
                BranchName = (UiLanguage.IsEnglish && v.Branch.NameEn != null ? v.Branch.NameEn : v.Branch.Name),
                TemplateName = (UiLanguage.IsEnglish && v.Template.NameEn != null ? v.Template.NameEn : v.Template.Name),
                ScheduledDate = v.ScheduledDate,
                RecurrenceType = v.RecurrenceType.ToString(),
                IsCompleted = v.IsCompleted,
                AuditId = v.AuditId,
                VisitGroupId = v.VisitGroupId
            })
            .ToListAsync();

        // 2026-10-09 — TEMPORARY «إعادة الزيارة»: the button only while the switch is on, on the
        // supervisor's completed visits with no worked-on ticket (AuditsController.Revisit re-checks).
        if (await AuditRevisitRules.IsEnabledAsync(_context))
        {
            var auditIds = visits.Where(v => v.IsCompleted && v.AuditId.HasValue).Select(v => v.AuditId!.Value).ToList();
            var blocked = await AuditRevisitRules.BlockedAuditIdsAsync(_context, auditIds);
            foreach (var v in visits.Where(v => v.IsCompleted && v.AuditId.HasValue))
                v.CanRevisit = !blocked.Contains(v.AuditId!.Value);
        }

        await VisitGroupContext.FillAsync(_context, _userManager, visits, supervisorId); // 2026-10-09

        return View(new SupervisorCalendarViewModel { Visits = visits });
    }

    /// <summary>
    /// Supervisor-facing details of one of their own Visits (2026-09-19) — reached by clicking a
    /// visit on Calendar or the SupervisorHome preview. Two sections: the branch and its manager
    /// (so the supervisor knows who to coordinate with on site), and the visit itself with the
    /// same same-day-gated "ابدأ التدقيق" action.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> Details(int id)
    {
        var supervisorId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty;

        var visit = await _context.Visits
            .Include(v => v.Branch)
            .Include(v => v.Template)
            .FirstOrDefaultAsync(v => v.Id == id);

        if (visit is null)
            return NotFound();

        if (visit.SupervisorId != supervisorId)
            return Forbid();

        // مدير الفرع، لو موجود — نفس الأسلوب المستخدم في DashboardController.BuildBranchRowsAsync
        var branchManager = (await PermissionHolders.UsersAsync(_context, _userManager, Policies.ViewBranchHome))
            .FirstOrDefault(u => u.ManagedBranchId == visit.BranchId);

        var vm = new SupervisorVisitDetailsViewModel
        {
            VisitId = visit.Id,
            BranchName = UiLanguage.Pick(visit.Branch.Name, visit.Branch.NameEn),
            BranchCode = visit.Branch.Code,
            BranchAddress = visit.Branch.Address,
            BranchCity = visit.Branch.City,
            BranchManagerName = branchManager?.FullName,
            BranchManagerEmail = branchManager?.Email,
            TemplateName = UiLanguage.Pick(visit.Template.Name, visit.Template.NameEn),
            ScheduledDate = visit.ScheduledDate,
            RecurrenceType = visit.RecurrenceType.ToString(),
            IsCompleted = visit.IsCompleted,
            AuditId = visit.AuditId,
            IsCancelled = visit.IsCancelled
        };

        // 2026-10-09: part of a «زيارة مجمّعة» — the same «مع: … — x من y مكتمل» line as the cards.
        if (visit.VisitGroupId.HasValue)
        {
            var row = new ScheduledVisitRow { Id = visit.Id, VisitGroupId = visit.VisitGroupId };
            await VisitGroupContext.FillAsync(_context, _userManager, new[] { row }, supervisorId);
            vm.GroupLine = VisitGroupContext.Line(row);
        }

        return View(vm);
    }

    private async Task<VisitEditViewModel> LoadEditViewModelAsync(Visit visit)
    {
        return new VisitEditViewModel
        {
            VisitId = visit.Id,
            CurrentSupervisorId = visit.SupervisorId,
            CurrentBranchId = visit.BranchId,
            CurrentTemplateId = visit.TemplateId,
            ScheduledDate = visit.ScheduledDate,
            RecurrenceType = visit.RecurrenceType.ToString(),
            SupervisorOptions = (await PermissionHolders.UsersAsync(_context, _userManager, Policies.SubmitVisits))
                .OrderBy(s => s.FullName)
                .Select(s => new SupervisorOption { Id = s.Id, FullName = s.FullName })
                .ToList(),
            BranchOptions = await _context.Branches.Where(b => b.IsActive || b.Id == visit.BranchId)
                .OrderBy(b => b.Name)
                .Select(b => new BranchOption { Id = b.Id, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name })
                .ToListAsync(),
            TemplateOptions = await _context.AuditTemplates.Where(t => t.IsActive || t.Id == visit.TemplateId)
                .OrderBy(t => t.Name)
                .Select(t => new TemplateOption { Id = t.Id, Name = UiLanguage.IsEnglish && t.NameEn != null ? t.NameEn : t.Name })
                .ToListAsync()
        };
    }

    /// <summary>2026-10-10 (positions plan, phase 4): one visit against the caller's ManageVisits scope (the
    /// «فروعه» branches, or a person the scope covers — own / department).</summary>
    private async Task<bool> VisitInScopeAsync(int branchId, string supervisorId)
    {
        var spec = await _scope.ScopeAsync(User, Policies.ManageVisits);
        return spec.IsAll || spec.BranchIds.Contains(branchId) || spec.UserIds.Contains(supervisorId);
    }

    private async Task<VisitsIndexViewModel> LoadIndexViewModelAsync(VisitListFilter filter)
    {
        var vm = await VisitListQuery.BuildIndexAsync(_context, _userManager, filter, HttpContext.RequestAborted,
            await _scope.ScopeAsync(User, Policies.ManageVisits)); // 2026-10-10: ManageVisits scope
        await VisitListQuery.LoadOptionsAsync(vm, _context, _userManager, HttpContext.RequestAborted);
        return vm;
    }
}
