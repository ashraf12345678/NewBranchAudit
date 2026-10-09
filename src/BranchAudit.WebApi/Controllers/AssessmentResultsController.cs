using System.Globalization;
using System.Text;
using BranchAudit.Application.Assessments;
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
/// 2026-10-02: Employee Assessments — «نتائج الامتحانات» (mockup 4) for QualityManager-tier roles:
/// exam picker, KPI tiles, status tabs + branch filter, the per-assignment table (best graded attempt),
/// the read-only attempt review, «تذكير», cancelling an assignment (soft), «اعتماد النتائج» (bulk release
/// of graded attempts), CSV export, «أصعب الأسئلة» (per PART, from snapshots, ≥ 3 answers) and the
/// audit-link hints. v2 (same day): «بانتظار التصحيح» status/KPI/tab, band + red-line columns, per-section
/// averages, and the manual grading screens (Grading queue, Grade, SaveGrade, CompleteGrading,
/// ReopenGrading — mockup 6). A fixed number of queries per page — no per-row queries.
/// </summary>
[Authorize(Policy = Policies.ManageAssessments)]
public class AssessmentResultsController : Controller
{
    private const int MinAnswersForHardest = 3;
    private const int HardestCount = 5;

    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAssessmentAttemptService _attempts;
    private readonly IAssessmentAssignmentService _assignments;
    private readonly IAssessmentReadService _read;
    private readonly IAssessmentSuggestionService _suggestions;
    private readonly INotificationService _notifications;
    private readonly IAssessmentGradingService _grading;
    private readonly IAssessmentOutcomeService _outcomes;
    private readonly IAssessmentReportPdfService _reportPdf;

    public AssessmentResultsController(IApplicationDbContext context, ICurrentUserService currentUser, UserManager<ApplicationUser> userManager,
        IAssessmentAttemptService attempts, IAssessmentAssignmentService assignments, IAssessmentReadService read,
        IAssessmentSuggestionService suggestions, INotificationService notifications, IAssessmentGradingService grading,
        IAssessmentOutcomeService outcomes, IAssessmentReportPdfService reportPdf)
    {
        _reportPdf = reportPdf;
        _context = context;
        _currentUser = currentUser;
        _userManager = userManager;
        _attempts = attempts;
        _assignments = assignments;
        _read = read;
        _suggestions = suggestions;
        _notifications = notifications;
        _grading = grading;
        _outcomes = outcomes;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? assessmentId, string? status, int? branchId)
    {
        var vm = await BuildAsync(assessmentId, status, branchId);
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Export(int assessmentId, string? status, int? branchId)
    {
        var vm = await BuildAsync(assessmentId, status, branchId);
        if (vm.AssessmentId is null)
            return NotFound();

        var sb = new StringBuilder();
        void Line(params string[] cells) =>
            sb.Append(string.Join(",", cells.Select(c => "\"" + c.Replace("\"", "\"\"") + "\""))).Append("\r\n");

        Line(UiText.T("مدير الفرع"), UiText.T("الفرع"), UiText.T("الحالة"), UiText.T("الدرجة"), UiText.T("المستوى"), UiText.T("خط أحمر"),
             UiText.T("المحاولات"), UiText.T("آخر ميعاد"), UiText.T("تاريخ التسليم"));
        foreach (var r in vm.Rows)
        {
            Line(r.UserName, r.BranchName, r.StatusLabel,
                 r.BestScore?.ToString("0.#", CultureInfo.InvariantCulture) ?? "",
                 r.BandLabel ?? "",
                 r.RedLineFailed ? UiText.T("إخفاق") : "",
                 $"{r.AttemptsUsed}/{r.MaxAttempts}",
                 r.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                 r.SubmittedAtLocal?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "");
        }

        // UTF-8 with BOM so Excel opens the Arabic correctly (same as VisitListQuery.BuildCsvAsync).
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        var fileName = UiText.T("نتائج {0} - {1}.csv", vm.ExamName, AppClock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return File(bytes, "text/csv; charset=utf-8", string.Concat(fileName.Split(Path.GetInvalidFileNameChars())));
    }

    /// <summary>Read-only review of any attempt (always with answers; the score once graded).</summary>
    [HttpGet]
    public async Task<IActionResult> Attempt(int id)
    {
        var vm = await _read.BuildResultAsync(id, null, managerView: true);
        if (vm is null)
            return NotFound();
        return View(vm);
    }

    /// <summary>2026-10-03: «تحميل التقرير» — the one-page «ملخص تنفيذي — نتيجة تقييم» as a QuestPDF download
    /// (AssessmentReportPdfService; replaced the same day's HTML print view). File name: `تقييم {name} {exam date}.pdf`
    /// (File(...) sends filename* = UTF-8, so the Arabic survives). 404 for an unknown attempt; while manual
    /// grading is pending → back to the attempt page with a toast.</summary>
    [HttpGet("AssessmentResults/{attemptId:int}/Report")]
    public async Task<IActionResult> Report(int attemptId)
    {
        var (vm, pdf) = await _reportPdf.BuildAsync(attemptId, _currentUser.UserId);
        if (vm is null)
            return NotFound();
        if (pdf is null)
        {
            TempData["ToastError"] = UiText.T("التقرير متاح بعد اكتمال التصحيح");
            return RedirectToAction(nameof(Attempt), new { id = attemptId });
        }
        return File(pdf, "application/pdf", AssessmentReportBuilder.FileName(vm));
    }

    /// <summary>«تذكير»: a notification now + ReminderSentAt (so the automatic one isn't sent again).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remind(int id, string? returnUrl)
    {
        var assignment = await _context.AssessmentAssignments.Include(a => a.Assessment).FirstOrDefaultAsync(a => a.Id == id);
        if (assignment is null)
            return NotFound();

        var progress = (await AssessmentProgress.LoadAsync(_context.AssessmentAssignments.Where(a => a.Id == id))).First();
        if (!progress.IsOpen)
        {
            TempData["ToastError"] = UiText.T("الإسناد ده مش مفتوح — مفيش داعي للتذكير.");
        }
        else
        {
            assignment.ReminderSentAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            await _notifications.NotifyAsync(assignment.AssignedToUserId,
                AssessmentAssignmentService.ReminderMessage(assignment.Assessment.Name, assignment.DueDate),
                NotificationEntityType.AssessmentAssignment, assignment.Id);
            TempData["ToastSuccess"] = UiText.T("اتبعت التذكير.");
        }
        return Back(returnUrl, assignment.AssessmentId);
    }

    /// <summary>Soft cancel. Its attempts and results stay; it leaves every list and stops a recurring series.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? returnUrl)
    {
        var assignment = await _context.AssessmentAssignments.Include(a => a.Assessment).FirstOrDefaultAsync(a => a.Id == id);
        if (assignment is null)
            return NotFound();

        if (assignment.CancelledAt is null)
        {
            assignment.CancelledAt = DateTime.UtcNow;
            assignment.CancelledByUserId = _currentUser.UserId;
            await _context.SaveChangesAsync();
            await _notifications.NotifyAsync(assignment.AssignedToUserId,
                $"اتلغى إسناد امتحان «{assignment.Assessment.Name}» — مش مطلوب منك تاني",
                NotificationEntityType.AssessmentAssignment, assignment.Id);
            TempData["ToastSuccess"] = UiText.T("تم إلغاء الإسناد.");
        }
        return Back(returnUrl, assignment.AssessmentId);
    }

    /// <summary>«اعتماد النتائج»: releases every GRADED, unreleased attempt of the exam (training tasks +
    /// one notification each). Attempts still awaiting manual grading stay — grade them first.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Release(int assessmentId, string? returnUrl)
    {
        if (!await _context.Assessments.AnyAsync(a => a.Id == assessmentId))
            return NotFound();

        await _attempts.FinalizeExpiredAsync(null, assessmentId);
        var pending = await _context.AssessmentAttempts
            .Include(t => t.Assignment).ThenInclude(a => a.Assessment)
            .Include(t => t.Sections)
            .Where(t => t.Assignment.AssessmentId == assessmentId && t.Assignment.CancelledAt == null && t.Status == AssessmentAttemptStatus.Graded)
            .AsSplitQuery()
            .ToListAsync();
        if (pending.Count == 0)
        {
            TempData["ToastError"] = UiText.T("مفيش نتايج متصححة بانتظار الاعتماد.");
            return Back(returnUrl, assessmentId);
        }

        var released = await _outcomes.ReleaseAsync(pending, notifyTaker: true);
        TempData["ToastSuccess"] = UiText.T("تم اعتماد {0} نتيجة.", released);
        return Back(returnUrl, assessmentId);
    }

    // ------------------------------------------------------------------ manual grading (mockup 6)

    /// <summary>The queue: every attempt awaiting manual grading, oldest first.</summary>
    [HttpGet]
    public async Task<IActionResult> Grading()
    {
        await _attempts.FinalizeExpiredAsync();
        return View(await _grading.BuildQueueAsync());
    }

    [HttpGet]
    public async Task<IActionResult> Grade(int id, int? part)
    {
        var vm = await _grading.BuildAsync(id, part);
        if (vm is null)
            return NotFound();
        return View(vm);
    }

    /// <summary>«حفظ والتالي» / «السؤال السابق»: saves the current part (rubric points, red-line toggle,
    /// comment), then goes to the next / previous part. Form fields: rubric[{itemId}] = points or "".</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveGrade(int id, int partId, string? go, decimal? single, bool redLineFailed, string? comment)
    {
        var rubric = new Dictionary<int, decimal?>();
        foreach (var (key, value) in Request.Form)
        {
            if (!key.StartsWith("rubric[", StringComparison.Ordinal) || !key.EndsWith(']')) continue;
            if (!int.TryParse(key["rubric[".Length..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemId)) continue;
            var raw = value.LastOrDefault(v => !string.IsNullOrWhiteSpace(v));
            rubric[itemId] = string.IsNullOrWhiteSpace(raw) ? null
                : decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : -1;
        }

        var error = await _grading.SavePartAsync(id, partId, rubric, single, redLineFailed, comment);
        if (error is not null)
        {
            TempData["ToastError"] = error;
            return RedirectToAction(nameof(Grade), new { id, part = partId });
        }

        var vm = await _grading.BuildAsync(id, partId);
        var index = vm?.Parts.FindIndex(p => p.PartId == partId) ?? -1;
        int? target = go switch
        {
            "prev" when index > 0 => vm!.Parts[index - 1].PartId,
            "next" when index >= 0 && index < vm!.Parts.Count - 1 => vm.Parts[index + 1].PartId,
            "next" => vm?.Parts.FirstOrDefault(p => !p.IsGraded)?.PartId ?? partId,
            _ => partId
        };
        TempData["ToastSuccess"] = UiText.T("اتحفظ التصحيح.");
        return RedirectToAction(nameof(Grade), new { id, part = target });
    }

    /// <summary>2026-10-03: AJAX save of one rubric item when a score button is clicked (anti-forgery token in the
    /// RequestVerificationToken header) — no page reload. <paramref name="points"/> = invariant decimal or "" (clear).
    /// Returns the refreshed totals so the page updates the badges, the parts list and the summary in place.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveGradeItem(int id, int partId, int itemId, string? points)
    {
        // unparsable → -1 so the service rejects it with its usual range message (same as SaveGrade)
        decimal? value = string.IsNullOrWhiteSpace(points) ? null
            : decimal.TryParse(points, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : -1;

        var error = await _grading.SaveRubricItemAsync(id, partId, itemId, value);
        if (error is not null)
            return BadRequest(new { ok = false, error });

        var vm = await _grading.BuildAsync(id, partId);
        if (vm?.Current is null)
            return NotFound(new { ok = false });
        return Json(new
        {
            ok = true,
            partTotal = AssessmentLabels.Points(vm.Current.Rubric.Sum(r => r.AwardedPoints ?? 0) + (vm.Current.ChoiceAwardedPoints ?? 0)),
            partGraded = vm.Current.IsGraded,
            runningTotal = AssessmentLabels.Points(vm.RunningTotal),
            remaining = vm.Remaining,
            remainingText = UiText.T("{0} أسئلة", vm.Remaining),
            allGraded = vm.AllGraded
        });
    }

    /// <summary>«اعتماد وإصدار النتيجة»: final result → Graded, and Released at once when the exam shows results immediately.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteGrading(int id)
    {
        var error = await _grading.CompleteAsync(id, _currentUser.UserId!);
        if (error is not null)
        {
            TempData["ToastError"] = error;
            return RedirectToAction(nameof(Grade), new { id });
        }
        var status = await _context.AssessmentAttempts.Where(t => t.Id == id).Select(t => t.Status).FirstAsync();
        TempData["ToastSuccess"] = status == AssessmentAttemptStatus.Released
            ? UiText.T("التصحيح خلص والنتيجة اتعتمدت واتبعتت للمدير.")
            : UiText.T("التصحيح خلص — النتيجة مستنية «اعتماد النتائج».");
        var next = await _context.AssessmentAttempts
            .Where(t => t.Status == AssessmentAttemptStatus.AwaitingGrading && t.Assignment.CancelledAt == null)
            .OrderBy(t => t.SubmittedAt).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        return next is int n ? RedirectToAction(nameof(Grade), new { id = n }) : RedirectToAction(nameof(Attempt), new { id });
    }

    /// <summary>Reopens grading of a graded, NOT yet released attempt.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReopenGrading(int id)
    {
        var error = await _grading.ReopenAsync(id);
        if (error is not null) TempData["ToastError"] = error;
        else TempData["ToastSuccess"] = UiText.T("التصحيح اتفتح تاني.");
        return RedirectToAction(nameof(Grade), new { id });
    }

    // ------------------------------------------------------------------ build

    private async Task<AssessmentResultsViewModel> BuildAsync(int? assessmentId, string? status, int? branchId)
    {
        var vm = new AssessmentResultsViewModel
        {
            Status = status is "passed" or "failed" or "incomplete" or "grading" ? status : "all",
            BranchId = branchId
        };

        vm.Exams = (await _context.Assessments
                .Where(a => a.Assignments.Any(x => x.CancelledAt == null) || a.Status == AssessmentStatus.Published)
                .OrderByDescending(a => a.Id)
                .Select(a => new { a.Id, a.Name, a.NameEn })
                .ToListAsync())
            .Select(a => new AssessmentPickOption { Id = a.Id, Name = UiLanguage.Pick(a.Name, a.NameEn) })
            .ToList();

        // lazy housekeeping first: submit attempts past their deadline, top up recurrences, reminders
        await _attempts.FinalizeExpiredAsync();
        vm.GradingQueueCount = await _grading.QueueCountAsync();

        var examId = assessmentId ?? vm.Exams.FirstOrDefault()?.Id;
        var exam = examId is int eid ? await _context.Assessments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == eid) : null;
        if (exam is null)
            return vm;

        await _assignments.TopUpAsync();

        vm.AssessmentId = exam.Id;
        vm.ExamName = UiLanguage.Pick(exam.Name, exam.NameEn);
        vm.PassingPercent = exam.PassingPercent;
        vm.ShowResultImmediately = exam.ShowResultImmediately;
        vm.CanCreateTasks = (await _userManager.GetUserAsync(User))?.ManagedDepartmentId is not null;

        var today = AppClock.Today;
        var now = DateTime.UtcNow;
        // The results page covers assignments that are open now or done — not future recurring occurrences.
        var all = (await AssessmentProgress.LoadAsync(_context.AssessmentAssignments
                .Where(a => a.AssessmentId == exam.Id && a.CancelledAt == null && a.AvailableFrom <= today)))
            .ToList();
        vm.MaxPoints = all.FirstOrDefault()?.MaxPoints ?? 0;
        vm.LastDueDate = all.Count == 0 ? null : all.Max(a => a.DueDate);
        vm.PendingReleaseCount = all.Sum(a => a.Submitted.Count(t => t.Status == AssessmentAttemptStatus.Graded));
        vm.AwaitingGradingCount = all.Sum(a => a.Submitted.Count(t => t.IsAwaitingGrading));

        var userIds = all.Select(a => a.AssignedToUserId).Distinct().ToList();
        var users = await _userManager.Users.Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);

        var rows = all.Select(p => ToRow(p, users.GetValueOrDefault(p.AssignedToUserId) ?? string.Empty, today, now)).ToList();

        // KPIs: whole exam
        vm.Assigned = rows.Count;
        vm.Completed = all.Count(p => p.SubmittedCount > 0);
        vm.Passed = all.Count(p => p.AnyPassed);
        vm.NotFinished = all.Count(p => p.SubmittedCount == 0);
        vm.LateCount = all.Count(p => p.SubmittedCount == 0 && p.DueDate < today);
        var bests = all.Where(p => p.Best is not null).Select(p => p.Best!.ScorePercent).ToList();
        vm.AverageScore = bests.Count == 0 ? null : Math.Round(bests.Average(), 1, MidpointRounding.AwayFromZero);

        vm.Branches = rows.Where(r => r.BranchId.HasValue).GroupBy(r => r.BranchId!.Value)
            .Select(g => new AssessmentPickOption { Id = g.Key, Name = g.First().BranchName })
            .OrderBy(b => b.Name).ToList();
        if (branchId is int bid) rows = rows.Where(r => r.BranchId == bid).ToList();

        vm.AllCount = rows.Count;
        vm.PassedCount = rows.Count(r => r.Bucket == "passed");
        vm.FailedCount = rows.Count(r => r.Bucket == "failed");
        vm.IncompleteCount = rows.Count(r => r.Bucket == "incomplete");
        vm.GradingCount = rows.Count(r => r.Bucket == "grading");
        vm.Rows = (vm.Status == "all" ? rows : rows.Where(r => r.Bucket == vm.Status))
            .OrderBy(r => r.Bucket switch { "grading" => 0, "incomplete" => r.IsLate ? 1 : 3, "failed" => 2, _ => 4 })
            .ThenBy(r => r.BestScore ?? 0)
            .ThenBy(r => r.BranchName)
            .ToList();

        // «أصعب الأسئلة» per PART, from the snapshots of graded attempts of this exam (≥ 3 answers):
        // auto parts = share that got full points; manual parts = average % of the points.
        var parts = await _context.AssessmentAttemptParts.AsNoTracking()
            .Where(p => p.AttemptQuestion.Attempt.Assignment.AssessmentId == exam.Id && p.AttemptQuestion.Attempt.Assignment.CancelledAt == null
                && (p.AttemptQuestion.Attempt.Status == AssessmentAttemptStatus.Graded || p.AttemptQuestion.Attempt.Status == AssessmentAttemptStatus.Released)
                && p.AwardedPoints != null)
            .Select(p => new
            {
                p.AttemptQuestion.SourceQuestionId,
                p.Order,
                p.Type,
                p.Points,
                Awarded = p.AwardedPoints ?? 0,
                p.Label,
                p.PromptSnapshot,
                p.PromptEnSnapshot,
                Stem = p.AttemptQuestion.StemSnapshot,
                StemEn = p.AttemptQuestion.StemEnSnapshot
            })
            .GroupBy(p => new { p.SourceQuestionId, p.Order, p.Type })
            .Select(g => new
            {
                g.Key.SourceQuestionId,
                g.Key.Order,
                g.Key.Type,
                Total = g.Count(),
                Full = g.Count(p => p.Awarded >= p.Points),
                Points = g.Sum(p => p.Points),
                Awarded = g.Sum(p => p.Awarded),
                Label = g.Max(p => p.Label),
                Prompt = g.Max(p => p.PromptSnapshot),
                PromptEn = g.Max(p => p.PromptEnSnapshot),
                Stem = g.Max(p => p.Stem),
                StemEn = g.Max(p => p.StemEn)
            })
            .Where(x => x.Total >= MinAnswersForHardest)
            .ToListAsync();
        vm.HardestParts = parts
            .Select(x =>
            {
                var manual = AssessmentScoring.IsManual(x.Type);
                var rate = manual
                    ? (x.Points == 0 ? 0 : (int)Math.Round(100m * x.Awarded / x.Points, MidpointRounding.AwayFromZero))
                    : (int)Math.Round(100.0 * x.Full / x.Total, MidpointRounding.AwayFromZero);
                var text = !string.IsNullOrWhiteSpace(x.Prompt) ? UiLanguage.Pick(x.Prompt!, x.PromptEn) : UiLanguage.Pick(x.Stem ?? string.Empty, x.StemEn);
                return new HardPartRow
                {
                    Reference = AssessmentQuestion.FormatReference(x.SourceQuestionId),
                    Label = x.Label,
                    Text = text.Length > 120 ? text[..120] + "…" : text,
                    IsManual = manual,
                    Answers = x.Total,
                    Rate = rate
                };
            })
            .OrderBy(x => x.Rate).ThenByDescending(x => x.Answers)
            .Take(HardestCount)
            .ToList();

        // Per-section averages over each assignment's best graded attempt (section snapshots, by name).
        var bestIds = all.Where(p => p.Best is not null).Select(p => p.Best!.Id).ToList();
        if (bestIds.Count > 0)
        {
            var sectionRows = await _context.AssessmentAttemptSections.AsNoTracking()
                .Where(s => bestIds.Contains(s.AttemptId) && s.MaxPoints > 0)
                .Select(s => new { s.Order, s.NameSnapshot, s.NameEnSnapshot, s.Score, s.MaxPoints })
                .ToListAsync();
            vm.SectionAverages = sectionRows
                .GroupBy(s => (s.Order, s.NameSnapshot, s.NameEnSnapshot))
                .OrderBy(g => g.Key.Order)
                .Select(g => new SectionAverageRow
                {
                    Name = UiLanguage.Pick(g.Key.NameSnapshot, g.Key.NameEnSnapshot),
                    Attempts = g.Count(),
                    AveragePercent = Math.Round(g.Average(s => AssessmentScoring.Percent(s.Score ?? 0, s.MaxPoints)), 1, MidpointRounding.AwayFromZero)
                })
                .ToList();
        }

        // Section 6 hint: failed ≥ 2 attempts of this exam AND their branch is weak in a linked audit category.
        var failedByUser = all.GroupBy(p => p.AssignedToUserId)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Submitted.Count(t => !t.Passed && !t.IsAwaitingGrading)));
        if (failedByUser.Values.Any(n => n >= 2))
        {
            var weak = await _suggestions.WeakBranchesAsync(await _suggestions.RelatedNamesForExamAsync(exam.Id));
            foreach (var (uid, failed) in failedByUser.Where(x => x.Value >= 2))
            {
                var p = all.Where(a => a.AssignedToUserId == uid).OrderByDescending(a => a.DueDate).First();
                if (p.BranchIdSnapshot is not int b) continue;
                var match = weak.SelectMany(w => w.Value.Select(x => (Category: w.Key, Branch: x))).FirstOrDefault(x => x.Branch.BranchId == b);
                if (match.Branch is null) continue;
                vm.Hints.Add(new AssessmentResultHint
                {
                    UserName = users.GetValueOrDefault(uid) ?? string.Empty,
                    BranchId = b,
                    BranchName = p.BranchName ?? match.Branch.BranchName,
                    FailedAttempts = failed,
                    AuditCategory = match.Category,
                    AuditsWithFailures = match.Branch.AuditsWithFailures,
                    AuditsConsidered = match.Branch.AuditsConsidered
                });
            }
        }

        return vm;
    }

    private static AssessmentResultRow ToRow(AssignmentProgress p, string userName, DateOnly today, DateTime now)
    {
        var state = p.State(today, now);
        var best = p.Best;
        var latest = p.LatestSubmitted;
        var awaitingGrading = state == AssignmentState.PendingRelease && latest?.IsAwaitingGrading == true;
        var late = p.SubmittedCount == 0 && p.DueDate < today && state != AssignmentState.InProgress;
        var (label, tone) = state switch
        {
            AssignmentState.InProgress => (UiText.T("جاري"), "--rgb-info"),
            AssignmentState.PendingRelease when awaitingGrading => (UiText.T("بانتظار التصحيح"), "--rgb-violet"),
            AssignmentState.PendingRelease => (UiText.T("بانتظار الاعتماد"), "--rgb-warning"),
            AssignmentState.Passed => (UiText.T("ناجح"), "--rgb-success"),
            AssignmentState.FailedCanRetry => (UiText.T("راسب"), "--rgb-warning"),
            AssignmentState.Failed => (UiText.T("راسب"), "--rgb-danger"),
            _ when late => (UiText.T("متأخر"), "--rgb-danger"),
            _ => (UiText.T("لم يبدأ"), "--rgb-info")
        };
        var parts = userName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = parts.Length == 0 ? "؟" : string.Concat(parts.Take(2).Select(s => s[0]));
        return new AssessmentResultRow
        {
            AssignmentId = p.Id,
            UserId = p.AssignedToUserId,
            UserName = userName,
            Initials = initials,
            BranchId = p.BranchIdSnapshot,
            BranchName = p.BranchName ?? "—",
            State = state,
            IsLate = late,
            StatusLabel = label,
            StatusVar = tone,
            BestScore = best?.ScorePercent,
            BestPassed = best?.Passed == true,
            BandLabel = best?.Band,
            BandTone = best?.BandTone ?? AssessmentBandTone.Success,
            RedLineFailed = best?.RedLineFailed == true,
            AttemptsUsed = p.SubmittedCount,
            MaxAttempts = p.MaxAttempts,
            DueDate = p.DueDate,
            SubmittedAtLocal = latest?.SubmittedAt is DateTime at ? AppClock.ToBusinessTime(at) : null,
            ReviewAttemptId = best?.Id ?? latest?.Id,
            GradeAttemptId = p.Submitted.FirstOrDefault(t => t.IsAwaitingGrading)?.Id,
            CanRemind = p.IsOpen && state != AssignmentState.PendingRelease,
            ReminderSentAt = p.ReminderSentAt,
            CanCancel = p.IsOpen,
            Bucket = awaitingGrading ? "grading" : p.AnyPassed ? "passed" : p.Submitted.Any(t => !t.IsAwaitingGrading) ? "failed" : "incomplete"
        };
    }

    private IActionResult Back(string? returnUrl, int assessmentId) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index), new { assessmentId });
}
