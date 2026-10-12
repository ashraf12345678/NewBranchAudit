using System.Globalization;
using System.Text.RegularExpressions;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.Application.Visits.Commands.CancelVisit;
using BranchAudit.Application.Visits.Commands.VisitGroups;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: VisitGroups — 2026-10-09 «زيارة مجمّعة». Scheduling one is VisitsController.Create
/// («زيارة مجمّعة؟ نعم»); each part is submitted through AuditsController like any visit. This controller
/// is the group page and its actions:
///   • Details / ExportPdf — ViewAnyVisit (the audit-report audience) + IBranchAccessService.
///   • Close («إقفال بالأجزاء المكتملة») / Reschedule («تأجيل الجزء الناقص») — DecideVisitGroups (QualityManager).
///   • Cancel — ManageVisits (same as cancelling a single visit).
/// Every rule lives in the Application commands; this only checks policies, branch scope and the
/// Identity-side "is a Supervisor" check.
/// </summary>
[Authorize]
public class VisitGroupsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ISender _mediator;
    private readonly IAuthorizationService _authorization;
    private readonly IBranchAccessService _branchAccess;
    private readonly IOrgScopeService _scope;
    private readonly AuditReportBuilder _reports;
    private readonly AuditPdfService _pdf;
    private readonly ILogger<VisitGroupsController> _logger;

    public VisitGroupsController(IApplicationDbContext context, UserManager<ApplicationUser> userManager, ISender mediator,
        IAuthorizationService authorization, IBranchAccessService branchAccess, IOrgScopeService scope, AuditReportBuilder reports, AuditPdfService pdf,
        ILogger<VisitGroupsController> logger)
    {
        _context = context;
        _userManager = userManager;
        _mediator = mediator;
        _authorization = authorization;
        _branchAccess = branchAccess;
        _scope = scope;
        _reports = reports;
        _pdf = pdf;
        _logger = logger;
    }

    [HttpGet]
    [Authorize(Policy = Policies.ViewAnyVisit)]
    public async Task<IActionResult> Details(int id)
    {
        var vm = await LoadDetailsAsync(id);
        if (vm is null)
            return NotFound();
        if (!await CanAccessGroupAsync(vm.Id)) // 2026-10-10: ViewAnyVisit scope
            return Forbid();
        return View(vm);
    }

    /// <summary>
    /// Combined PDF of a closed group: cover (combined score, partial flag, each template's score + inspector)
    /// then each submitted part's own report (AuditReportBuilder → AuditPdfService, the same pipeline as
    /// Audits/ExportPdf). Same audience as Details.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.ViewAnyVisit)]
    public async Task<IActionResult> ExportPdf(int id)
    {
        var vm = await LoadDetailsAsync(id);
        if (vm is null)
            return NotFound();
        if (!await CanAccessGroupAsync(vm.Id)) // 2026-10-10: ViewAnyVisit scope
            return Forbid();
        if (vm.IsCancelled || vm.Status == VisitGroupStatus.InProgress)
        {
            TempData["ToastError"] = UiText.T("الـ PDF المجمّع متاح بعد ما الزيارة المجمّعة تتقفل.");
            return RedirectToAction(nameof(Details), new { id });
        }

        var reports = new List<AuditReportViewModel>();
        foreach (var part in vm.Parts.Where(p => p.AuditId.HasValue))
        {
            var audit = await _reports.LoadAuditForReportAsync(part.AuditId!.Value);
            if (audit is not null)
                reports.Add(await _reports.BuildReportAsync(audit));
        }

        var cover = new GroupPdfCover
        {
            GroupId = vm.Id,
            BranchName = vm.BranchName,
            VisitDate = vm.ScheduledDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            CombinedScore = vm.CombinedScore,
            IsPartial = vm.IsPartial,
            CompletedParts = vm.CompletedParts,
            ClosedText = vm.ClosedAt is not DateTime closedAt ? null
                : vm.ClosedByName is not null
                    ? UiText.T("أقفلها: {0} — {1}", vm.ClosedByName, AppClock.ToBusinessTime(closedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
                    : UiText.T("اكتملت تلقائيًا بآخر جزء — {0}", AppClock.ToBusinessTime(closedAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            Parts = vm.Parts.Select(p => new GroupPdfPart
            {
                TemplateName = p.TemplateName,
                SupervisorName = p.SupervisorName,
                StatusLabel = p.IsCompleted ? UiText.T("تمت") : UiText.T("لم يُنفَّذ (أُقفلت الزيارة)"),
                Score = p.Score,
                IncludeInScoring = p.IncludeInScoring
            }).ToList()
        };

        byte[] bytes;
        try
        {
            bytes = await _pdf.GenerateGroupPdfAsync(cover, reports);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Group PDF export failed for visit group {VisitGroupId}", id);
            TempData["ToastError"] = UiText.T("تعذر إنشاء ملف PDF. برجاء إبلاغ مسؤول النظام.");
            return RedirectToAction(nameof(Details), new { id });
        }

        var safeBranch = Regex.Replace(Regex.Replace(vm.BranchName, @"[\\/:*?""<>|\p{Cc}]", " "), @"\s+", " ").Trim();
        var fileName = safeBranch.Length == 0
            ? $"VisitGroupReport-{vm.Id}-{cover.VisitDate}.pdf"
            : $"{UiText.T("تقرير زيارة مجمّعة")} - {safeBranch} - {cover.VisitDate}.pdf";
        return File(bytes, "application/pdf", fileName);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.DecideVisitGroups)]
    public async Task<IActionResult> Close(int id)
    {
        if (!await CanAccessGroupAsync(id))
            return Forbid();

        try
        {
            await _mediator.Send(new CloseVisitGroupCommand { VisitGroupId = id });
            TempData["ToastSuccess"] = UiText.T("تم إقفال الزيارة المجمّعة بالأجزاء المكتملة.");
        }
        catch (ValidationAppException ex)
        {
            TempData["ToastError"] = ErrorText(ex);
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.DecideVisitGroups)]
    public async Task<IActionResult> Reschedule(int id, int visitId, DateOnly newDate, string? newSupervisorId)
    {
        if (!await CanAccessGroupAsync(id))
            return Forbid();

        // The part must belong to this group (the command re-checks everything else).
        if (!await _context.Visits.AnyAsync(v => v.Id == visitId && v.VisitGroupId == id))
            return NotFound();

        if (!string.IsNullOrWhiteSpace(newSupervisorId))
        {
            var supervisor = await _userManager.FindByIdAsync(newSupervisorId);
            if (supervisor is null || !await PermissionHolders.UserAsync(_context, _userManager, supervisor, Policies.SubmitVisits))
            {
                TempData["ToastError"] = UiText.T("المشرف المحدد غير صالح.");
                return RedirectToAction(nameof(Details), new { id });
            }
        }

        try
        {
            await _mediator.Send(new RescheduleVisitGroupPartCommand { VisitId = visitId, NewDate = newDate, NewSupervisorId = newSupervisorId });
            TempData["ToastSuccess"] = UiText.T("تم تأجيل الجزء.");
        }
        catch (ValidationAppException ex)
        {
            TempData["ToastError"] = ErrorText(ex);
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageVisits)]
    public async Task<IActionResult> Cancel(int id, CancelVisitScope scope, string? returnUrl)
    {
        if (!await CanAccessGroupAsync(id))
            return Forbid();

        try
        {
            var count = await _mediator.Send(new CancelVisitGroupCommand { VisitGroupId = id, Scope = scope });
            TempData["ToastSuccess"] = count > 1
                ? UiText.T("تم حذف {0} زيارات.", count)
                : UiText.T("تم حذف الزيارة.");
        }
        catch (ValidationAppException ex)
        {
            TempData["ToastError"] = ErrorText(ex);
            if (!Url.IsLocalUrl(returnUrl))
                return RedirectToAction(nameof(Details), new { id });
        }
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Visits");
    }

    private static string ErrorText(ValidationAppException ex) =>
        string.Join(" ", ex.Errors.SelectMany(e => e.Value).Distinct().Select(m => UiText.T(m)));

    /// <summary>2026-10-10 (positions plan, phase 4): the ViewAnyVisit scope — the group's branch is one of the
    /// «فروعه» branches, or one of its parts belongs to a person the scope covers (own / department).</summary>
    private async Task<bool> CanAccessGroupAsync(int id)
    {
        var group = await _context.VisitGroups.Where(g => g.Id == id)
            .Select(g => new { g.BranchId, Supervisors = g.Parts.Select(p => p.SupervisorId).ToList() })
            .FirstOrDefaultAsync();
        if (group is null)
            return false;
        var spec = await _scope.ScopeAsync(User, Policies.ViewAnyVisit);
        return spec.IsAll || spec.BranchIds.Contains(group.BranchId) || group.Supervisors.Any(spec.UserIds.Contains);
    }

    private async Task<VisitGroupDetailsViewModel?> LoadDetailsAsync(int id)
    {
        var group = await _context.VisitGroups.AsNoTracking()
            .Include(g => g.Branch)
            .Include(g => g.Parts).ThenInclude(p => p.Template)
            .Include(g => g.Parts).ThenInclude(p => p.Audit)
            .FirstOrDefaultAsync(g => g.Id == id);
        if (group is null)
            return null;

        var today = AppClock.Today;
        var auditIds = group.Parts.Where(p => p.AuditId.HasValue).Select(p => p.AuditId!.Value).ToList();

        var tickets = await _context.Tickets.AsNoTracking()
            .Where(t => t.SourceAuditAnswer != null && auditIds.Contains(t.SourceAuditAnswer.AuditId))
            .OrderBy(t => t.Id)
            .Select(t => new
            {
                t.Id,
                AuditId = t.SourceAuditAnswer!.AuditId,
                TypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                t.Status,
                t.Severity,
                WorkOrderStage = _context.WorkOrders.Where(w => w.TicketId == t.Id).Select(w => (WorkOrderStage?)w.Stage).FirstOrDefault()
            })
            .ToListAsync();

        var userIds = group.Parts.Select(p => p.SupervisorId)
            .Append(group.CreatedByUserId)
            .Append(group.ClosedByUserId)
            .Append(group.RescheduledByUserId)
            .Where(u => !string.IsNullOrEmpty(u))
            .Distinct()
            .ToList();
        var names = await _userManager.Users
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName);
        string NameOf(string? userId) => userId is not null && names.TryGetValue(userId, out var n) ? n : UiText.T("غير معروف");

        var canManage = (await _authorization.AuthorizeAsync(User, Policies.ManageVisits)).Succeeded;
        var cancellable = !group.IsCancelled && !group.IsClosed && !group.Parts.Any(p => p.IsCompleted || p.AuditId.HasValue);

        var vm = new VisitGroupDetailsViewModel
        {
            Id = group.Id,
            BranchId = group.BranchId,
            BranchName = UiLanguage.Pick(group.Branch.Name, group.Branch.NameEn),
            ScheduledDate = group.ScheduledDate,
            RecurrenceType = group.RecurrenceType.ToString(),
            Status = group.Status,
            IsCancelled = group.IsCancelled,
            IsIncomplete = VisitGroupRules.IsIncomplete(group, today),
            CombinedScore = group.CombinedScore,
            IsPartial = group.IsPartial,
            ClosedAt = group.ClosedAt,
            ClosedByName = group.ClosedByUserId is null ? null : NameOf(group.ClosedByUserId),
            RescheduledAt = group.RescheduledAt,
            RescheduledByName = group.RescheduledByUserId is null ? null : NameOf(group.RescheduledByUserId),
            CreatedByName = NameOf(group.CreatedByUserId),
            Today = today,
            CanDecide = (await _authorization.AuthorizeAsync(User, Policies.DecideVisitGroups)).Succeeded,
            CanCancel = canManage && cancellable,
            Parts = group.Parts.OrderBy(p => p.Id).Select(p => new VisitGroupPartRow
            {
                VisitId = p.Id,
                TemplateName = UiLanguage.Pick(p.Template.Name, p.Template.NameEn),
                IncludeInScoring = p.Template.IncludeInScoring,
                SupervisorId = p.SupervisorId,
                SupervisorName = NameOf(p.SupervisorId),
                ScheduledDate = p.ScheduledDate,
                IsCompleted = p.IsCompleted,
                IsCancelled = p.IsCancelled,
                AuditId = p.AuditId,
                Score = p.Audit?.TotalScore,
                TicketsCount = tickets.Count(t => t.AuditId == p.AuditId)
            }).ToList(),
            Tickets = tickets.Select(t => new VisitInfoTicketRow
            {
                Id = t.Id,
                TypeName = t.TypeName,
                StatusLabel = MaintenanceText.TicketStatusLabel(t.Status),
                SeverityLabel = MaintenanceText.SeverityLabel(t.Severity),
                WorkOrderStageLabel = t.WorkOrderStage is WorkOrderStage stage ? MaintenanceText.StageLabel(stage) : null
            }).ToList()
        };

        if (vm.CanCancel && group.RecurrenceGroupId is Guid seriesId)
            vm.FollowingCount = await _context.VisitGroups.Cancellable()
                .CountAsync(g => g.RecurrenceGroupId == seriesId && g.ScheduledDate >= group.ScheduledDate);

        if (vm.CanDecide && !group.IsCancelled && !group.IsClosed)
            vm.SupervisorOptions = (await PermissionHolders.UsersAsync(_context, _userManager, Policies.SubmitVisits))
                .Where(u => u.IsActive)
                .OrderBy(u => u.FullName)
                .Select(u => new SupervisorOption { Id = u.Id, FullName = u.FullName })
                .ToList();

        return vm;
    }
}
