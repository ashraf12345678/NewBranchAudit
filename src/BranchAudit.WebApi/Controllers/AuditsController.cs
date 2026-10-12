using BranchAudit.Application.Audits;
using BranchAudit.Application.Audits.Commands.SubmitAudit;
using BranchAudit.WebApi.Localization;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Filters;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Audits (the actual UI flow for a Supervisor submitting one) — was VisitsController
/// until 2026-09-19, renamed to free up "Visit"/"Visits" for the (now much more central)
/// visit-scheduling feature. Folds in QualityManagerController's "view any branch's full report"
/// action, which was a near-duplicate of the Supervisor report (same Audit data, same
/// category-score table) minus a per-question answers section and an ownership check. The two
/// stay separate actions (Report vs Details) because the two roles are legitimately shown
/// different levels of detail.
///
/// 2026-09-19, later the same day: Visit became the sole entry point of the audit process — a
/// Supervisor can no longer freely pick any branch and start an audit (SelectBranch was removed
/// entirely). Create now requires a VisitId from one of the Supervisor's own, due, not-yet-
/// completed Visits (see VisitsController.Calendar, where every "ابدأ التدقيق" link comes from),
/// and both the branch and the template are locked to what that Visit specifies — the Supervisor
/// has nothing left to pick.
/// </summary>
[Authorize]
public class AuditsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly ISender _mediator;
    private readonly IFileStorageService _fileStorage;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationService _authorization;
    private readonly AuditPdfService _pdf;
    private readonly ILogger<AuditsController> _logger;
    private readonly IWebHostEnvironment _env;
    private readonly AuditReportBuilder _reports;
    private readonly IOrgScopeService _scope;

    public AuditsController(
        IApplicationDbContext context,
        ICurrentUserService currentUser,
        ISender mediator,
        IFileStorageService fileStorage,
        UserManager<ApplicationUser> userManager,
        IAuthorizationService authorization,
        AuditPdfService pdf,
        ILogger<AuditsController> logger,
        IWebHostEnvironment env,
        AuditReportBuilder reports,
        IOrgScopeService scope)
    {
        _authorization = authorization;
        _pdf = pdf;
        _logger = logger;
        _context = context;
        _currentUser = currentUser;
        _mediator = mediator;
        _fileStorage = fileStorage;
        _userManager = userManager;
        _env = env;
        _reports = reports;
        _scope = scope;
    }

    /// <summary>
    /// 2026-09-19: only reachable via a "ابدأ التدقيق" link on one of the caller's own Visits
    /// (VisitsController.Calendar / Dashboard/SupervisorHome), and only does anything useful on
    /// the visit's exact ScheduledDate — but every check here is real server-side enforcement,
    /// not just "the button happened to be hidden": a forged direct request gets Forbid()/
    /// NotFound() same as a legitimate one that's simply too early/late/already done, and
    /// SubmitAuditCommandHandler re-checks all of this again independently on POST regardless of
    /// what this GET already validated (defense in depth, not trust-the-caller-already-checked).
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> Create(int visitId)
    {
        var supervisorId = _currentUser.UserId!;

        var visit = await _context.Visits
            .Include(v => v.Branch)
            .Include(v => v.Template)
            .FirstOrDefaultAsync(v => v.Id == visitId);

        if (visit is null)
            return NotFound();

        if (visit.SupervisorId != supervisorId)
            return Forbid();

        // 2026-10-01: a cancelled visit can't be started (SubmitAuditCommandHandler re-checks on POST).
        if (visit.IsCancelled)
        {
            TempData["ToastError"] = UiText.T("تم إلغاء هذه الزيارة.");
            return RedirectToAction("Calendar", "Visits");
        }

        if (visit.IsCompleted || visit.AuditId.HasValue)
        {
            TempData["ToastError"] = UiText.T("تم تنفيذ هذه الزيارة بالفعل.");
            return RedirectToAction("Calendar", "Visits");
        }

        // 2026-09-19: AppClock.Today — see its own doc comment for why not DateTime.UtcNow.
        if (visit.ScheduledDate != AppClock.Today)
        {
            TempData["ToastError"] = UiText.T("لا يمكن بدء هذه الزيارة إلا في تاريخها المحدد.");
            return RedirectToAction("Calendar", "Visits");
        }

        var vm = await LoadCreateAuditViewModelAsync(visit);
        if (vm.Questions.Count == 0)
        {
            TempData["ToastError"] = UiText.T("لا توجد أسئلة فعالة لهذا القالب.");
            return RedirectToAction("Calendar", "Visits");
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.SubmitVisits)]
    [RequestSizeLimit(AuditUploadLimits.MaxRequestBytes)]
    [AuditUploadSizeGuard]
    public async Task<IActionResult> Create(int visitId, List<AnswerInputModel> answers)
    {
        var supervisorId = _currentUser.UserId!;

        var visit = await _context.Visits
            .Include(v => v.Branch)
            .Include(v => v.Template)
            .FirstOrDefaultAsync(v => v.Id == visitId);

        if (visit is null)
            return NotFound();

        if (visit.SupervisorId != supervisorId)
            return Forbid();

        // A retry whose first attempt was saved but whose response never arrived (network drop):
        // send the supervisor to that report instead of an "already done" error, so the browser
        // draft gets cleared.
        if (IsScriptRequest() && visit.IsCompleted && visit.AuditId.HasValue)
            return Json(new { ok = true, alreadySubmitted = true, redirectUrl = Url.Action(nameof(Report), new { auditId = visit.AuditId.Value }) });

        return await SubmitFormAsync(visit, answers, revisitAudit: null);
    }

    /// <summary>
    /// 2026-10-09 — TEMPORARY «إعادة الزيارة»: the supervisor reopens their own completed visit. Same
    /// view as Create (Create.cshtml in edit mode), pre-filled with the saved answers, notes, counts,
    /// corrections and photos. Nothing is changed until the POST below succeeds. Refused (toast +
    /// redirect) when the switch is off, the visit isn't theirs / isn't completed, or a ticket from it
    /// was already worked on (AuditRevisitRules) — the same checks run again on POST and inside the
    /// resubmit transaction.
    /// 2026-10-09 (later): also a QualityManager on any supervisor's visit (Policies.RevisitAnyVisit) —
    /// no attribute policy here because access is "own visit + SubmitVisits" OR "RevisitAnyVisit";
    /// LoadRevisitAsync enforces both. The audit stays in the supervisor's name.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Revisit(int visitId)
    {
        var (visit, audit, onBehalf, refusal) = await LoadRevisitAsync(visitId);
        if (refusal is not null)
            return refusal;

        var vm = await LoadCreateAuditViewModelAsync(visit!, audit);
        vm.Answers = audit!.Answers
            .Select(a => new AnswerInputModel
            {
                QuestionId = a.QuestionId,
                IsChecked = a.IsChecked,
                CountValue = a.CountValue,
                Notes = a.Notes,
                CorrectedOnSite = a.CorrectedOnSite,
                CorrectionNote = a.CorrectionNote
            })
            .ToList();
        return View(nameof(Create), vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(AuditUploadLimits.MaxRequestBytes)]
    [AuditUploadSizeGuard]
    public async Task<IActionResult> Revisit(int visitId, List<AnswerInputModel> answers)
    {
        var (visit, audit, onBehalf, refusal) = await LoadRevisitAsync(visitId);
        if (refusal is not null)
            return refusal;

        return await SubmitFormAsync(visit!, answers, audit, onBehalf);
    }

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة»: the shared checks of Revisit GET/POST. Returns the
    /// visit + its audit (answers, attachments) + whether the caller is a QualityManager acting for the
    /// visit's supervisor, or the response to send instead (JSON for the fetch submit, toast + redirect
    /// otherwise).</summary>
    private async Task<(Visit? Visit, Audit? Audit, bool OnBehalf, IActionResult? Refusal)> LoadRevisitAsync(int visitId)
    {
        var visit = await _context.Visits
            .Include(v => v.Branch)
            .Include(v => v.Template)
            .FirstOrDefaultAsync(v => v.Id == visitId);

        if (visit is null)
            return (null, null, false, NotFound());

        // Own visit (Supervisor) or any visit (RevisitAnyVisit = QualityManager).
        var isOwnVisit = visit.SupervisorId == _currentUser.UserId
            && (await _authorization.AuthorizeAsync(User, Policies.SubmitVisits)).Succeeded;
        var onBehalf = !isOwnVisit && (await _authorization.AuthorizeAsync(User, Policies.RevisitAnyVisit)).Succeeded;
        if (!isOwnVisit && !onBehalf)
            return (null, null, false, Forbid());

        string? error = null;
        Audit? audit = null;
        if (!await AuditRevisitRules.IsEnabledAsync(_context))
            error = AuditRevisitRules.DisabledMessage;
        else if (!visit.IsCompleted || !visit.AuditId.HasValue)
            error = "لا يمكن إعادة زيارة لم تُنفَّذ بعد.";
        else
        {
            audit = await _context.Audits
                .Include(a => a.Answers).ThenInclude(a => a.Attachments)
                .FirstOrDefaultAsync(a => a.Id == visit.AuditId.Value);
            // the audit must be the visit's supervisor's (both for the supervisor and for a QM acting for them)
            if (audit is null || audit.SupervisorId != visit.SupervisorId)
                return (null, null, false, Forbid());
            if ((await AuditRevisitRules.BlockedAuditIdsAsync(_context, new[] { audit.Id })).Count > 0)
                error = AuditRevisitRules.BlockedMessage;
        }

        if (error is null)
            return (visit, audit, onBehalf, null);

        error = UiText.T(error);
        if (IsScriptRequest())
            return (null, null, false, UnprocessableEntity(new { ok = false, errors = new[] { error } }));
        TempData["ToastError"] = error;
        if (onBehalf)
            return (null, null, false, visit.AuditId.HasValue
                ? RedirectToAction(nameof(Details), new { auditId = visit.AuditId.Value })
                : RedirectToAction("Index", "Dashboard"));
        return (null, null, false, visit.AuditId.HasValue
            ? RedirectToAction(nameof(Report), new { auditId = visit.AuditId.Value })
            : RedirectToAction("Calendar", "Visits"));
    }

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة»: the visit id for the report's button, or null when
    /// the switch is off or a ticket from this audit was already worked on (Revisit re-checks all of it).</summary>
    private async Task<int?> RevisitVisitIdAsync(Audit audit)
    {
        if (!await AuditRevisitRules.IsEnabledAsync(_context)
            || (await AuditRevisitRules.BlockedAuditIdsAsync(_context, new[] { audit.Id })).Count > 0)
            return null;

        return await _context.Visits
            .Where(v => v.AuditId == audit.Id && v.IsCompleted && v.SupervisorId == audit.SupervisorId)
            .Select(v => (int?)v.Id)
            .FirstOrDefaultAsync();
    }

    /// <summary>The body of the Create POST (2026-10-06 fetch/JSON behavior unchanged), shared on
    /// 2026-10-09 with the TEMPORARY Revisit POST: <paramref name="revisitAudit"/> non-null = send a
    /// ResubmitAuditCommand that overwrites that audit, keeping the photos in Answers[i].KeepAttachmentIds.
    /// <paramref name="onBehalf"/> = a QualityManager's revisit (already authorized by LoadRevisitAsync):
    /// the command keeps the supervisor as owner and the QM lands on Audits/Details instead of Report.</summary>
    private async Task<IActionResult> SubmitFormAsync(Visit visit, List<AnswerInputModel>? answers, Audit? revisitAudit, bool onBehalf = false)
    {
        var visitId = visit.Id;

        // 2026-10-06: Create.cshtml now submits with fetch (X-Requested-With) and gets JSON back, so a
        // lost session or a failed post never navigates away from a filled form. A plain form post
        // (no script) still gets the redirect / re-rendered view exactly as before.
        var isScriptSubmit = IsScriptRequest();

        var vm = await LoadCreateAuditViewModelAsync(visit, revisitAudit);
        vm.Answers = answers ?? new();

        var answerDtos = new List<SubmitAuditAnswerDto>();

        foreach (var answer in vm.Answers)
        {
            // revisit: existing photos still on the form count toward the per-question cap.
            var keptIds = revisitAudit is null ? new List<int>() : answer.KeepAttachmentIds.Distinct().ToList();
            var newPhotoSlots = Math.Max(0, AuditUploadLimits.MaxPhotosPerQuestion - keptIds.Count);

            var dto = new SubmitAuditAnswerDto
            {
                QuestionId = answer.QuestionId,
                IsChecked = answer.IsChecked,
                CountValue = answer.CountValue,
                Notes = answer.Notes,
                CorrectedOnSite = answer.CorrectedOnSite,
                CorrectionNote = answer.CorrectionNote,
                KeepAttachmentIds = keptIds
            };

            // 2026-09-19: مبقاش مشروط بـ !answer.IsChecked — سؤال Count مالوش راديو "نعم/لا"
            // أصلًا (IsChecked هتبقى false افتراضيًا من الـ model binding)، فربط الرفع بيه كان
            // هيمنع أي صورة اختيارية على إجابة "نعم" كمان. الصورة بترفع لو اتحددت، والتحقق من
            // "لازم صورة" الفعلي بيحصل في SubmitAuditCommandHandler بناءً على نوع السؤال.
            // 2026-10-01: أكتر من صورة لكل سؤال. الحد (5) بيتطبق في الفورم؛ هنا بنقصّ أي زيادة
            // لو حد بعت الطلب من بره الفورم، بدل ما نخزن عدد مفتوح من الملفات.
            foreach (var photo in answer.Photos
                         .Where(p => p is not null && p.Length > 0)
                         .Take(newPhotoSlots))
            {
                await using var stream = photo.OpenReadStream();
                var url = await _fileStorage.SaveAsync(stream, photo.FileName, photo.ContentType);
                dto.PhotoUrls.Add(url);
            }

            answerDtos.Add(dto);
        }

        // 2026-10-09: revisit → ResubmitAuditCommand (same handler; overwrites the visit's audit).
        var command = revisitAudit is null ? new SubmitAuditCommand() : new ResubmitAuditCommand { OnBehalfOfSupervisor = onBehalf };
        command.VisitId = visitId;
        command.VisitDate = DateTime.UtcNow; // ignored on a revisit — the audit keeps its own VisitDate
        command.Answers = answerDtos;

        try
        {
            var result = await _mediator.Send(command);
            if (revisitAudit is not null) // shown on the report the browser goes to next (fetch or plain post)
                TempData["ToastSuccess"] = UiText.T("تم حفظ الزيارة بعد التعديل.");
            var reportAction = onBehalf ? nameof(Details) : nameof(Report); // Report is the supervisor's own page
            if (isScriptSubmit)
                return Json(new { ok = true, redirectUrl = Url.Action(reportAction, new { auditId = result.AuditId }) });
            return RedirectToAction(reportAction, new { auditId = result.AuditId });
        }
        catch (ValidationAppException ex)
        {
            vm.ErrorMessages = ex.Errors.SelectMany(e => e.Value).ToList();
            if (isScriptSubmit)
                return UnprocessableEntity(new { ok = false, errors = vm.ErrorMessages });
            // revisit, plain post: re-show only the existing photos that were still kept on the form.
            if (revisitAudit is not null)
            {
                var kept = vm.Answers.SelectMany(a => a.KeepAttachmentIds).ToHashSet();
                foreach (var list in vm.ExistingPhotos.Values)
                    list.RemoveAll(p => !kept.Contains(p.Id));
            }
            return View(nameof(Create), vm);
        }
    }

    /// <summary>2026-10-10 (phase 4): one audit against a ViewAnyVisit scope (same rule as the Index filter).</summary>
    private static bool AuditVisible(ScopeSpec spec, Audit audit) =>
        spec.IsAll || spec.BranchIds.Contains(audit.BranchId) || spec.UserIds.Contains(audit.SupervisorId);

    private bool IsScriptRequest() =>
        string.Equals(Request.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// "تقارير التدقيق" (2026-09-29, sidebar redesign): every submitted audit across all branches,
    /// newest first, filterable by branch / supervisor / visit date, 25 per page. Same audience as
    /// Details (ViewAnyVisit) — the rows link straight to it.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.ViewAnyVisit)]
    public async Task<IActionResult> Index(int? branchId, string? supervisorId, DateOnly? from, DateOnly? to, int page = 1)
    {
        const int pageSize = 25;

        var query = _context.Audits.AsQueryable();
        // 2026-10-10 (positions plan, phase 4): the ViewAnyVisit scope — All, or the «فروعه» branches, or audits by
        // the people the scope covers (own / department).
        var spec = await _scope.ScopeAsync(User, Policies.ViewAnyVisit);
        if (!spec.IsAll)
        {
            var scopeBranches = spec.BranchIds;
            var scopeUsers = spec.UserIds;
            query = query.Where(a => scopeBranches.Contains(a.BranchId) || scopeUsers.Contains(a.SupervisorId));
        }
        if (branchId.HasValue)
            query = query.Where(a => a.BranchId == branchId.Value);
        if (!string.IsNullOrEmpty(supervisorId))
            query = query.Where(a => a.SupervisorId == supervisorId);
        if (from.HasValue)
        {
            var fromDt = from.Value.ToDateTime(TimeOnly.MinValue);
            query = query.Where(a => a.VisitDate >= fromDt);
        }
        if (to.HasValue)
        {
            var toExclusive = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);
            query = query.Where(a => a.VisitDate < toExclusive);
        }

        // 2026-10-09: the average comes from ScoredResults with the same filters — the rows still list every
        // audit (parts of a «زيارة مجمّعة» included), but a closed group counts once with its combined score.
        var scored = ScoredResults.Of(_context, string.IsNullOrEmpty(supervisorId) ? null : supervisorId);
        // 2026-10-10 (phase 4): a limited scope averages its «فروعه» branches only (results have no single supervisor).
        if (!spec.IsAll)
        {
            var averageBranches = spec.BranchIds;
            scored = scored.Where(r => averageBranches.Contains(r.BranchId));
        }
        if (branchId.HasValue)
            scored = scored.Where(a => a.BranchId == branchId.Value);
        if (from.HasValue)
        {
            var fromDt = from.Value.ToDateTime(TimeOnly.MinValue);
            scored = scored.Where(a => a.VisitDate >= fromDt);
        }
        if (to.HasValue)
        {
            var toExclusive = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);
            scored = scored.Where(a => a.VisitDate < toExclusive);
        }

        var vm = new AuditsIndexViewModel
        {
            BranchId = branchId,
            SupervisorId = supervisorId,
            From = from,
            To = to,
            PageSize = pageSize,
            TotalCount = await query.CountAsync(),
            // 2026-10-02: الصفوف كلها بتظهر، لكن المتوسط من القوالب المحتسبة بس
            AverageScore = await scored.Select(a => (decimal?)a.TotalScore).AverageAsync()
        };
        if (vm.AverageScore.HasValue)
            vm.AverageScore = Math.Round(vm.AverageScore.Value, 1);
        vm.Page = Math.Clamp(page, 1, vm.PageCount);

        vm.Rows = await query
            .OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id)
            .Skip((vm.Page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditListRow
            {
                AuditId = a.Id,
                BranchName = (UiLanguage.IsEnglish && a.Branch.NameEn != null ? a.Branch.NameEn : a.Branch.Name),
                TemplateName = (UiLanguage.IsEnglish && a.Template.NameEn != null ? a.Template.NameEn : a.Template.Name),
                IncludeInScoring = a.Template.IncludeInScoring,
                SupervisorId = a.SupervisorId,
                VisitDate = a.VisitDate,
                TotalScore = a.TotalScore
            })
            .ToListAsync();

        var supervisors = await PermissionHolders.UsersAsync(_context, _userManager, Policies.SubmitVisits);
        var nameById = supervisors.ToDictionary(u => u.Id, u => u.FullName);
        // مشرف اتشال دوره بعد ما عمل تدقيق — اسمه لسه لازم يظهر في الصف.
        var missingIds = vm.Rows.Select(r => r.SupervisorId).Where(id => !nameById.ContainsKey(id)).Distinct().ToList();
        if (missingIds.Count > 0)
            foreach (var u in await _userManager.Users.Where(u => missingIds.Contains(u.Id)).ToListAsync())
                nameById[u.Id] = u.FullName;
        foreach (var row in vm.Rows)
            row.SupervisorName = nameById.GetValueOrDefault(row.SupervisorId, UiText.T("غير معروف"));

        vm.Supervisors = supervisors.OrderBy(u => u.FullName).Select(u => (u.Id, u.FullName)).ToList();
        vm.Branches = (await _context.Branches
                .OrderByDescending(b => b.IsActive).ThenBy(b => b.Name)
                .Select(b => new { b.Id, b.Name, b.NameEn })
                .ToListAsync())
            .Select(b => (b.Id, UiLanguage.Pick(b.Name, b.NameEn)))
            .ToList();

        return View(vm);
    }

    [HttpGet]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> History()
    {
        var supervisorId = _currentUser.UserId!;

        var visits = await _context.Audits
            .Include(a => a.Branch)
            .Where(a => a.SupervisorId == supervisorId)
            .OrderByDescending(a => a.SubmittedAt)
            .Select(a => new VisitRow
            {
                AuditId = a.Id,
                BranchName = (UiLanguage.IsEnglish && a.Branch.NameEn != null ? a.Branch.NameEn : a.Branch.Name),
                VisitDate = a.VisitDate,
                TotalScore = a.TotalScore
            })
            .ToListAsync();

        return View(new HistoryViewModel { Visits = visits });
    }

    /// <summary>A supervisor's own visit report. Had an explicit route to preserve bookmarks
    /// across the original Razor Pages → MVC conversion; updated 2026-09-19 to match this
    /// controller's rename (VisitsController → AuditsController) — old `/Visits/Report/{id}`
    /// links now 404. Since the 2026-09-19 report redesign it renders the same layout as
    /// Details (see BuildReportAsync); only the ownership check differs.</summary>
    [HttpGet("Audits/Report/{auditId:int}")]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> Report(int auditId)
    {
        var audit = await LoadAuditForReportAsync(auditId);
        if (audit is null)
            return NotFound();

        // مش سامحين مشرف يشوف تقرير زيارة مشرف تاني — ده فرق عن "نطاق الفروع" (Data Scope):
        // ملكية السجل نفسه، مش عضوية الفرع، عشان أكتر من مشرف ممكن يكونوا متابعين لنفس الفرع.
        if (audit.SupervisorId != _currentUser.UserId)
            return Forbid();

        var page = await BuildReportPageAsync(audit);

        // 2026-10-09 — TEMPORARY «إعادة الزيارة»: the button only when Revisit would accept it now.
        page.RevisitVisitId = await RevisitVisitIdAsync(audit);

        return View(page);
    }

    /// <summary>QualityManager-facing: any branch's any visit. Same layout as Report.</summary>
    [HttpGet]
    [Authorize(Policy = Policies.ViewAnyVisit)]
    public async Task<IActionResult> Details(int auditId)
    {
        var audit = await LoadAuditForReportAsync(auditId);
        if (audit is null)
            return NotFound();
        if (!AuditVisible(await _scope.ScopeAsync(User, Policies.ViewAnyVisit), audit)) // 2026-10-10: ViewAnyVisit scope
            return NotFound();

        var page = await BuildReportPageAsync(audit);

        // 2026-10-09 — TEMPORARY «إعادة الزيارة» for the QualityManager (RevisitAnyVisit), on the supervisor's behalf.
        if ((await _authorization.AuthorizeAsync(User, Policies.RevisitAnyVisit)).Succeeded)
            page.RevisitVisitId = await RevisitVisitIdAsync(audit);

        return View(page);
    }

    /// <summary>
    /// 2026-09-19: downloads the report as a real PDF — same data and same access rules as the HTML
    /// report: a supervisor may export only their own audit (as Report), anyone with ViewAnyVisit
    /// may export any (as Details). Anyone else gets 403, not a PDF.
    ///
    /// 2026-09-22: rendered in-process by QuestPDF (see AuditPdfService), drawing the "Design B —
    /// emerald" client template directly — no external process, so this works on hosts that can't
    /// start a browser. Supersedes the 2026-09-21 headless-Chromium attempt (removed — that
    /// approach needed Chrome/Edge on the server, which the shared host doesn't allow to start).
    /// </summary>
    [HttpGet("Audits/ExportPdf/{auditId:int}")]
    public async Task<IActionResult> ExportPdf(int auditId)
    {
        var audit = await LoadAuditForReportAsync(auditId);
        if (audit is null)
            return NotFound();

        var isOwnSupervisorAudit = audit.SupervisorId == _currentUser.UserId
            && (await _authorization.AuthorizeAsync(User, Policies.SubmitVisits)).Succeeded;
        var canViewAny = (await _authorization.AuthorizeAsync(User, Policies.ViewAnyVisit)).Succeeded;

        // 2026-10-10 (positions plan, phase 4): "any visit" is limited by the ViewAnyVisit scope.
        if (canViewAny && !isOwnSupervisorAudit && !AuditVisible(await _scope.ScopeAsync(User, Policies.ViewAnyVisit), audit))
            canViewAny = false;
        if (!isOwnSupervisorAudit && !canViewAny)
            return Forbid();

        var vm = await BuildReportAsync(audit);

        byte[] bytes;
        try
        {
            bytes = await _pdf.GeneratePdfAsync(vm);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PDF export failed for audit {AuditId}", auditId);
            TempData["ToastError"] = UiText.T("تعذر إنشاء ملف PDF. برجاء إبلاغ مسؤول النظام.");
            return RedirectToAction(canViewAny ? nameof(Details) : nameof(Report), new { auditId });
        }

        // 2026-10-01: "تقرير الجودة - {الفرع} - {تاريخ الزيارة}.pdf" بلغة الواجهة. File(..., fileName)
        // بيكتب Content-Disposition فيه filename* (UTF-8) فالاسم العربي بيظهر صح في Chrome/Edge.
        return File(bytes, "application/pdf", BuildPdfFileName(audit));
    }

    // 2026-10-01: download name for ExportPdf — localized label + branch name (UiLanguage.Pick) + the
    // audit's visit date (Latin digits). Falls back to the old id-based name if the branch name is
    // empty after stripping Windows-invalid filename characters.
    private static string BuildPdfFileName(Audit audit)
    {
        var date = audit.VisitDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var branchName = audit.Branch is null ? "" : UiLanguage.Pick(audit.Branch.Name, audit.Branch.NameEn);
        var safeBranch = Regex.Replace(Regex.Replace(branchName, @"[\\/:*?""<>|\p{Cc}]", " "), @"\s+", " ").Trim();

        return safeBranch.Length == 0
            ? $"AuditReport-{audit.Id}-{date}.pdf"
            : $"{UiText.T("تقرير الجودة")} - {safeBranch} - {date}.pdf";
    }

    /// <summary>
    /// 2026-09-22, later the same day: re-added (a version of this existed briefly for the
    /// abandoned 2026-09-21 Chromium attempt) after a report of "still can't download the report
    /// after deploy, works fine on localhost" with no more specific error available on that host.
    /// Admin-only, plain text: environment info, whether the report's fonts are all present, and a
    /// real (tiny, data-free) QuestPDF render so a genuine environment failure (e.g. its native
    /// Skia dependency refusing to load on that host/architecture) shows up here with a full
    /// exception instead of just the generic toast ExportPdf shows on a real report.
    ///
    /// 2026-09-22, later still: the environment/tiny-PDF checks above passed on the actual
    /// production host but a real export was still failing, which just proves QuestPDF itself
    /// works there and the failure is specific to a real audit's data (photos in particular, per
    /// the thumbnail fix earlier the same day). Optional ?auditId= now runs the exact same
    /// pipeline ExportPdf uses (BuildReportAsync → BuildReportDataAsync → GeneratePdfAsync, same
    /// audit, real photos) but reports the real exception here instead of hiding it behind
    /// ExportPdf's generic toast — no access-scope check beyond this action's own admin gate,
    /// since it never returns the PDF itself, only success/failure + timing.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Policies.ViewAdminHub)]
    public async Task<IActionResult> PdfDiagnostics(int? auditId = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"وقت الفحص (UTC): {DateTime.UtcNow:u}");
        sb.AppendLine($"نظام التشغيل: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
        sb.AppendLine($"معمارية العملية (Process architecture): {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($".NET: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"ContentRootPath: {_env.ContentRootPath}");
        sb.AppendLine($"WebRootPath: {_env.WebRootPath}");

        var fontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts", "report");
        var fontCount = Directory.Exists(fontsDir) ? Directory.GetFiles(fontsDir, "*.ttf").Length : 0;
        sb.AppendLine($"خطوط التقرير (Fonts/report/*.ttf): {fontCount}/10 في {fontsDir}");

        sb.AppendLine();
        sb.AppendLine("— اختبار توليد PDF حقيقي (صفحة واحدة، بدون بيانات/صور) —");
        try
        {
            var bytes = _pdf.GenerateTestPdf();
            sb.AppendLine($"النتيجة: نجح ({bytes.Length} bytes)");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PdfDiagnostics test render failed");
            sb.AppendLine("النتيجة: فشل");
            sb.AppendLine(ex.ToString());
        }

        if (auditId.HasValue)
        {
            sb.AppendLine();
            sb.AppendLine($"— اختبار تصدير تقرير حقيقي (Audit #{auditId}) —");
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var audit = await LoadAuditForReportAsync(auditId.Value);
                if (audit is null)
                {
                    sb.AppendLine("النتيجة: التدقيق غير موجود.");
                }
                else
                {
                    var photoCount = audit.Answers.SelectMany(a => a.Attachments).Count();
                    sb.AppendLine($"عدد الصور المرفقة بهذا التدقيق: {photoCount}");

                    var vm = await BuildReportAsync(audit);
                    var afterBuild = stopwatch.ElapsedMilliseconds;
                    var bytes = await _pdf.GeneratePdfAsync(vm);
                    stopwatch.Stop();
                    sb.AppendLine($"النتيجة: نجح ({bytes.Length} bytes) — بناء البيانات: {afterBuild}ms، الإجمالي: {stopwatch.ElapsedMilliseconds}ms");
                }
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.LogError(ex, "PdfDiagnostics real export test failed for audit {AuditId}", auditId);
                sb.AppendLine($"النتيجة: فشل بعد {stopwatch.ElapsedMilliseconds}ms");
                sb.AppendLine(ex.ToString());
            }
        }

        return Content(sb.ToString(), "text/plain; charset=utf-8");
    }

    /// <summary>2026-09-22: wraps BuildReportAsync's AuditReportViewModel together with the same
    /// ReportData the PDF export draws from (images skipped — the live page renders each photo's
    /// own Url), so Report/Details can render the "Design B" look without a second computation.</summary>
    private async Task<AuditReportPageViewModel> BuildReportPageAsync(Audit audit)
    {
        var summary = await BuildReportAsync(audit);
        return new AuditReportPageViewModel
        {
            Summary = summary,
            Design = await _pdf.BuildReportDataAsync(summary, includeImages: false)
        };
    }

    // 2026-10-09: the report builder moved to Services/AuditReportBuilder (unchanged) — the «زيارة مجمّعة»
    // combined PDF builds its part sections with it too.
    private Task<Audit?> LoadAuditForReportAsync(int auditId) => _reports.LoadAuditForReportAsync(auditId);

    private Task<AuditReportViewModel> BuildReportAsync(Audit audit) => _reports.BuildReportAsync(audit);

    /// <summary>2026-10-09: <paramref name="revisitAudit"/> (TEMPORARY «إعادة الزيارة», loaded with
    /// Answers + Attachments) switches the form to edit mode: the questions are the ones that audit
    /// answered (the same set SubmitAuditCommandHandler scores a resubmit on, even if some were
    /// deactivated since) and its photos are listed per question.</summary>
    private async Task<CreateAuditViewModel> LoadCreateAuditViewModelAsync(Visit visit, Audit? revisitAudit = null)
    {
        var questionsQuery = _context.AuditQuestions.Include(q => q.Category).AsQueryable();
        if (revisitAudit is null)
        {
            questionsQuery = questionsQuery.Where(q => q.Category.TemplateId == visit.TemplateId && q.IsActive);
        }
        else
        {
            var answeredIds = revisitAudit.Answers.Select(a => a.QuestionId).Distinct().ToList();
            questionsQuery = questionsQuery.Where(q => answeredIds.Contains(q.Id));
        }

        var questions = await questionsQuery
            .OrderBy(q => q.Category.Order).ThenBy(q => q.Order)
            .Select(q => new QuestionViewModel
            {
                Id = q.Id,
                Text = (UiLanguage.IsEnglish && q.TextEn != null ? q.TextEn : q.Text),
                CategoryName = (UiLanguage.IsEnglish && q.Category.NameEn != null ? q.Category.NameEn : q.Category.Name),
                RequiresPhotoOnNegative = q.RequiresPhotoOnNegative,
                QuestionType = q.QuestionType.ToString(),
                PointsPerUnit = q.PointsPerUnit,
                MaxDeduction = q.MaxDeduction,
                Weight = q.Weight
            })
            .ToListAsync();

        var vm = new CreateAuditViewModel
        {
            VisitId = visit.Id,
            BranchName = UiLanguage.Pick(visit.Branch.Name, visit.Branch.NameEn),
            TemplateName = UiLanguage.Pick(visit.Template.Name, visit.Template.NameEn),
            Questions = questions
        };

        if (revisitAudit is not null)
        {
            vm.IsRevisit = true;
            vm.RevisitAuditId = revisitAudit.Id;
            vm.RevisitVisitDate = revisitAudit.VisitDate;
            vm.RevisitDraftStamp = $"{revisitAudit.Id}.{(revisitAudit.UpdatedAt ?? revisitAudit.SubmittedAt).Ticks}";
            // 2026-10-09: a QualityManager editing a supervisor's visit (access already checked by LoadRevisitAsync).
            if (revisitAudit.SupervisorId != _currentUser.UserId)
                vm.RevisitSupervisorName = (await _userManager.FindByIdAsync(revisitAudit.SupervisorId))?.FullName ?? UiText.T("غير معروف");
            vm.ExistingPhotos = revisitAudit.Answers
                .GroupBy(a => a.QuestionId)
                .ToDictionary(
                    g => g.Key,
                    g => g.SelectMany(a => a.Attachments)
                        .OrderBy(att => att.Id)
                        .Select(att => new ExistingPhotoViewModel { Id = att.Id, Url = att.FileUrl })
                        .ToList());
        }

        return vm;
    }
}
