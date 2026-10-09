using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-02: Employee Assessments — the taker's side («تقييماتي»): history (mockup 8), the start /
/// instructions screen, the full-screen exam (mockup 6, auto-saved over AJAX), submit, and the result
/// (mockup 7). Policy TakeAssessments (BranchManager for now) and, on EVERY action, the assignment's
/// AssignedToUserId must be the caller — enforced inside the services' queries (someone else's id
/// is simply "not found"). Open is the notification-bell target and is open to any signed-in user.
/// </summary>
[Authorize(Policy = Policies.TakeAssessments)]
public class MyAssessmentsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IAssessmentAttemptService _attempts;
    private readonly IAssessmentAssignmentService _assignments;
    private readonly IAssessmentReadService _read;
    private readonly IAuthorizationService _authorization;
    private readonly UserManager<ApplicationUser> _userManager;

    public MyAssessmentsController(IApplicationDbContext context, ICurrentUserService currentUser, IAssessmentAttemptService attempts,
        IAssessmentAssignmentService assignments, IAssessmentReadService read, IAuthorizationService authorization,
        UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
        _context = context;
        _currentUser = currentUser;
        _attempts = attempts;
        _assignments = assignments;
        _read = read;
        _authorization = authorization;
    }

    private string UserId => _currentUser.UserId!;

    [HttpGet]
    public async Task<IActionResult> Index(string? tab)
    {
        await _attempts.FinalizeExpiredAsync(UserId);
        await _assignments.TopUpAsync(UserId);
        return View(await _read.BuildHistoryAsync(UserId, tab));
    }

    /// <summary>The exam page: the running attempt (resume) or the instructions/start screen.</summary>
    [HttpGet]
    public async Task<IActionResult> Exam(int id)
    {
        await _attempts.FinalizeExpiredAsync(UserId);

        var progress = (await AssessmentProgress.LoadAsync(
            _context.AssessmentAssignments.Where(a => a.Id == id && a.AssignedToUserId == UserId))).FirstOrDefault();
        if (progress is null)
            return NotFound();

        if (progress.Running is { } running && progress.CancelledAt is null)
        {
            var exam = await _attempts.BuildExamAsync(running.Id, UserId);
            if (exam is not null)
                return View(exam);
        }

        var assigner = await _context.AssessmentAssignments.Where(a => a.Id == id)
            .Select(a => a.AssignedByUserId).FirstAsync();
        var assignerName = (await _userManager.FindByIdAsync(assigner))?.FullName ?? string.Empty;
        var today = AppClock.Today;
        return View("Start", new ExamStartViewModel
        {
            AssignmentId = progress.Id,
            ExamName = progress.ExamName,
            Instructions = progress.Instructions,
            AssignerName = assignerName,
            DueDate = progress.DueDate,
            IsOverdue = progress.IsLate(today),
            QuestionCount = progress.QuestionCount,
            MaxPoints = progress.MaxPoints,
            SectionCount = await _context.AssessmentSections.CountAsync(s => s.AssessmentId == progress.AssessmentId),
            HasRedLines = await _context.AssessmentFixedQuestions.AnyAsync(f => f.AssessmentId == progress.AssessmentId && f.Question.Parts.Any(p => p.IsRedLine)),
            TimeLimitMinutes = progress.TimeLimitMinutes,
            PassingPercent = progress.PassingPercent,
            MaxAttempts = progress.MaxAttempts,
            AttemptsUsed = progress.SubmittedCount,
            ShowAnswersAfterSubmit = progress.ShowAnswersAfterSubmit,
            BlockedReason = progress.StartBlockedReason(today, DateTime.UtcNow),
            LastAttemptId = progress.LatestSubmitted?.Id
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Start(int id)
    {
        var (attemptId, error) = await _attempts.StartAsync(id, UserId);
        if (error is not null)
            TempData["ToastError"] = error;
        return RedirectToAction(nameof(Exam), new { id });
    }

    /// <summary>AJAX auto-save of one question (anti-forgery token in the RequestVerificationToken header).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveAnswer(int id, [FromBody] ExamSaveRequest request)
    {
        if (request is null)
            return BadRequest(new { error = "invalid" });

        var result = await _attempts.SaveAnswerAsync(id, UserId, request);
        return result.Outcome switch
        {
            SaveOutcome.Saved => Json(new { ok = true, remainingSeconds = result.RemainingSeconds }),
            SaveOutcome.Closed => Json(new { ok = false, redirect = Url.Action(nameof(Result), new { id = result.AttemptId }) }),
            SaveOutcome.NotFound => NotFound(new { error = "not found" }),
            _ => BadRequest(new { error = "invalid" })
        };
    }

    /// <summary>Timer re-sync (every minute / when the tab comes back). Also triggers the server-side
    /// auto-submit when the deadline has passed.</summary>
    [HttpGet]
    public async Task<IActionResult> Status(int id)
    {
        await _attempts.FinalizeExpiredAsync(UserId);
        var attempt = await _context.AssessmentAttempts.AsNoTracking()
            .Where(t => t.Id == id && t.Assignment.AssignedToUserId == UserId)
            .Select(t => new { t.SubmittedAt, t.DeadlineAt, Cancelled = t.Assignment.CancelledAt != null })
            .FirstOrDefaultAsync();
        if (attempt is null)
            return NotFound();
        if (attempt.SubmittedAt is not null || attempt.Cancelled)
            return Json(new { redirect = attempt.SubmittedAt is not null ? Url.Action(nameof(Result), new { id }) : Url.Action(nameof(Index)) });
        return Json(new { remainingSeconds = AssessmentProgress.RemainingSeconds(attempt.DeadlineAt, DateTime.UtcNow) });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit(int id, bool auto)
    {
        var attempt = await _attempts.SubmitAsync(id, UserId, auto);
        if (attempt is null)
            return NotFound();
        return RedirectToAction(nameof(Result), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Result(int id)
    {
        var vm = await _read.BuildResultAsync(id, UserId, managerView: false);
        if (vm is null)
            return NotFound();
        return View(vm);
    }

    /// <summary>
    /// Notification target (EntityLinks): the assignee goes to the exam / its latest result; a
    /// ManageAssessments user goes to the exam's results page. Anyone else: not found.
    /// </summary>
    [HttpGet]
    [AllowAnonymous] // the class policy would lock a Quality Manager out; both cases are checked below
    public async Task<IActionResult> Open(int id)
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();

        var assignment = await _context.AssessmentAssignments.AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new
            {
                a.AssignedToUserId,
                a.AssessmentId,
                LatestSubmitted = a.Attempts.Where(t => t.SubmittedAt != null).OrderByDescending(t => t.AttemptNumber).Select(t => (int?)t.Id).FirstOrDefault(),
                Running = a.Attempts.Any(t => t.SubmittedAt == null)
            })
            .FirstOrDefaultAsync();
        if (assignment is null)
            return NotFound();

        if (assignment.AssignedToUserId == UserId && (await _authorization.AuthorizeAsync(User, Policies.TakeAssessments)).Succeeded)
        {
            return assignment.LatestSubmitted is int attemptId && !assignment.Running
                ? RedirectToAction(nameof(Result), new { id = attemptId })
                : RedirectToAction(nameof(Exam), new { id });
        }

        if ((await _authorization.AuthorizeAsync(User, Policies.ManageAssessments)).Succeeded)
            return RedirectToAction("Index", "AssessmentResults", new { assessmentId = assignment.AssessmentId });

        return NotFound();
    }
}
