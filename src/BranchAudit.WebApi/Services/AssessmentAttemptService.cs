using BranchAudit.WebApi.Authorization;
using System.Globalization;
using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public enum SaveOutcome { Saved, NotFound, Invalid, Closed }

public sealed record SaveAnswerResult(SaveOutcome Outcome, int? RemainingSeconds = null, int? AttemptId = null);

/// <summary>
/// 2026-10-02: Employee Assessments — the life of an attempt, all server-side:
///   • Start: ownership, not cancelled, attempts left, cooldown passed, no other running attempt (if
///     one exists it is resumed instead). Draws the questions per section (AssessmentDraw) and snapshots
///     sections, questions, parts, options (with IsCorrect) and rubric items into the attempt, sets
///     DeadlineAt — one SaveChanges = one transaction. A unique (AssignmentId, AttemptNumber) index turns
///     a double «ابدأ» into a resume.
///   • Save: one PART's answer (options / number / text) and/or the question's flag and the current
///     index, rejected once submitted or after DeadlineAt + 30s grace (the attempt is then submitted).
///   • Submit: auto-grades every part the server can grade (AssessmentScoring.AutoGrade). With manual
///     parts (Written / ChoiceWithJustification) → AwaitingGrading + a notification to the assigner and
///     the Quality Managers; without → final result (AssessmentOutcomeService.FinalizeAsync).
///   • FinalizeExpired: any unsubmitted attempt past DeadlineAt + grace is submitted with what was saved
///     and marked AutoSubmitted — called whenever pages load attempts, so closing the browser can't
///     dodge the timer.
/// Every taker method takes the caller's user id and only touches that user's attempts.
/// </summary>
public interface IAssessmentAttemptService
{
    Task<(int? AttemptId, string? Error)> StartAsync(int assignmentId, string userId, CancellationToken ct = default);
    Task<SaveAnswerResult> SaveAnswerAsync(int attemptId, string userId, ExamSaveRequest request, CancellationToken ct = default);
    Task<AssessmentAttempt?> SubmitAsync(int attemptId, string userId, bool auto, CancellationToken ct = default);
    Task FinalizeExpiredAsync(string? userId = null, int? assessmentId = null, CancellationToken ct = default);
    Task<ExamViewModel?> BuildExamAsync(int attemptId, string userId, CancellationToken ct = default);
}

public class AssessmentAttemptService : IAssessmentAttemptService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly INotificationService _notifications;
    private readonly IAssessmentAssignmentService _assignments;
    private readonly IAssessmentOutcomeService _outcomes;
    private readonly ILogger<AssessmentAttemptService> _logger;
    private readonly IPermissionService _permissions;

    public AssessmentAttemptService(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        INotificationService notifications, IAssessmentAssignmentService assignments, IAssessmentOutcomeService outcomes,
        ILogger<AssessmentAttemptService> logger, IPermissionService permissions)
    {
        _context = context;
        _userManager = userManager;
        _notifications = notifications;
        _assignments = assignments;
        _outcomes = outcomes;
        _logger = logger;
        _permissions = permissions;
    }

    // ------------------------------------------------------------------ start

    public async Task<(int? AttemptId, string? Error)> StartAsync(int assignmentId, string userId, CancellationToken ct = default)
    {
        await FinalizeExpiredAsync(userId, null, ct);

        var progress = (await AssessmentProgress.LoadAsync(
            _context.AssessmentAssignments.Where(a => a.Id == assignmentId && a.AssignedToUserId == userId), ct)).FirstOrDefault();
        if (progress is null)
            return (null, UiText.T("الامتحان غير موجود."));

        // Resume instead of starting a second attempt.
        if (progress.Running is { } running)
            return (running.Id, null);

        var blocked = progress.StartBlockedReason(BranchAudit.Domain.Common.AppClock.Today, DateTime.UtcNow);
        if (blocked is not null)
            return (null, blocked);

        var exam = await _context.Assessments.AsNoTracking()
            .Include(a => a.Sections).ThenInclude(s => s.FixedQuestions)
            .Include(a => a.Sections).ThenInclude(s => s.CategoryRules)
            .AsSplitQuery()
            .FirstAsync(a => a.Id == progress.AssessmentId, ct);

        var sections = exam.Sections.OrderBy(s => s.Order).ThenBy(s => s.Id).Select(s => new DrawSection(
            s.Name, s.NameEn, s.PassPercent,
            s.FixedQuestions.OrderBy(f => f.Order).Select(f => f.QuestionId).ToList(),
            s.CategoryRules.OrderBy(r => r.Id).Select(r => (r.CategoryId, r.Count, r.QuestionPoints)).ToList())).ToList();
        var drawn = await AssessmentDraw.DrawAsync(_context, sections, exam.ShuffleQuestionsAndOptions, Random.Shared, ct);
        if (drawn.Count == 0)
            return (null, UiText.T("الامتحان ده مفيهوش أسئلة متاحة دلوقتي — كلّم مدير الجودة."));

        var now = DateTime.UtcNow;
        var attempt = new AssessmentAttempt
        {
            AssignmentId = assignmentId,
            AttemptNumber = progress.Attempts.Count == 0 ? 1 : progress.Attempts.Max(a => a.AttemptNumber) + 1,
            Status = AssessmentAttemptStatus.InProgress,
            StartedAt = now,
            DeadlineAt = exam.TimeLimitMinutes is int minutes ? now.AddMinutes(minutes) : null,
            TotalCount = drawn.Count,
            MaxPoints = drawn.Sum(d => d.Question.Points)
        };

        // Only sections that actually got questions are snapshotted (order kept).
        var sectionSnapshots = new Dictionary<int, AssessmentAttemptSection>();
        foreach (var index in drawn.Select(d => d.SectionIndex).Distinct().OrderBy(i => i))
        {
            var s = sections[index];
            var snapshot = new AssessmentAttemptSection
            {
                Order = sectionSnapshots.Count,
                NameSnapshot = s.Name,
                NameEnSnapshot = s.NameEn,
                PassPercent = s.PassPercent,
                MaxPoints = drawn.Where(d => d.SectionIndex == index).Sum(d => d.Question.Points)
            };
            sectionSnapshots[index] = snapshot;
            attempt.Sections.Add(snapshot);
        }

        for (var i = 0; i < drawn.Count; i++)
        {
            var d = drawn[i];
            var q = d.Question;
            var question = new AssessmentAttemptQuestion
            {
                Order = i,
                AttemptSection = sectionSnapshots[d.SectionIndex],
                SourceQuestionId = q.Id,
                CategoryNameSnapshot = q.Category.Name,
                CategoryNameEnSnapshot = q.Category.NameEn,
                StemSnapshot = q.Stem,
                StemEnSnapshot = q.StemEn,
                ImagePathSnapshot = q.ImagePath,
                ExplanationSnapshot = q.Explanation,
                ExplanationEnSnapshot = q.ExplanationEn,
                SkillType = q.SkillType,
                Points = q.Points
            };
            for (var p = 0; p < d.Parts.Count; p++)
            {
                var (part, options, rubric) = (d.Parts[p].Part, d.Parts[p].Options, d.Parts[p].Rubric);
                var snap = new AssessmentAttemptPart
                {
                    Order = p,
                    Label = d.Parts.Count > 1 ? part.Label : null,
                    PromptSnapshot = part.Prompt,
                    PromptEnSnapshot = part.PromptEn,
                    Type = part.Type,
                    Points = part.Points,
                    IsRedLine = part.IsRedLine,
                    NumericAnswer = part.NumericAnswer,
                    NumericTolerance = part.NumericTolerance,
                    Unit = part.Unit,
                    UnitEn = part.UnitEn,
                    ModelAnswer = part.ModelAnswer,
                    ModelAnswerEn = part.ModelAnswerEn,
                    MaxChars = part.MaxChars,
                    ChoicePoints = part.ChoicePoints
                };
                for (var j = 0; j < options.Count; j++)
                    snap.Options.Add(new AssessmentAttemptOption
                    {
                        Order = j,
                        TextSnapshot = options[j].Text,
                        TextEnSnapshot = options[j].TextEn,
                        IsCorrect = options[j].IsCorrect
                    });
                for (var r = 0; r < rubric.Count; r++)
                    snap.RubricItems.Add(new AssessmentAttemptRubricItem
                    {
                        Order = r,
                        TextSnapshot = rubric[r].Text,
                        TextEnSnapshot = rubric[r].TextEn,
                        Points = rubric[r].Points,
                        ModelAnswer = rubric[r].ModelAnswer,
                        ModelAnswerEn = rubric[r].ModelAnswerEn
                    });
                question.Parts.Add(snap);
            }
            attempt.Questions.Add(question);
        }

        _context.AssessmentAttempts.Add(attempt);
        try
        {
            await _context.SaveChangesAsync(ct); // attempt + whole snapshot in one transaction
        }
        catch (DbUpdateException ex)
        {
            // Another request started the same attempt number first → resume that one.
            _logger.LogInformation(ex, "Concurrent start of assignment {AssignmentId}; resuming the existing attempt", assignmentId);
            ((DbContext)_context).ChangeTracker.Clear();
            var existing = await _context.AssessmentAttempts
                .Where(t => t.AssignmentId == assignmentId && t.SubmittedAt == null)
                .Select(t => (int?)t.Id).FirstOrDefaultAsync(ct);
            return existing is int id ? (id, null) : (null, UiText.T("حصلت مشكلة — حاول تاني."));
        }

        return (attempt.Id, null);
    }

    // ------------------------------------------------------------------ save

    public async Task<SaveAnswerResult> SaveAnswerAsync(int attemptId, string userId, ExamSaveRequest request, CancellationToken ct = default)
    {
        var attempt = await _context.AssessmentAttempts
            .Include(t => t.Assignment)
            .FirstOrDefaultAsync(t => t.Id == attemptId && t.Assignment.AssignedToUserId == userId, ct);
        if (attempt is null) return new SaveAnswerResult(SaveOutcome.NotFound);
        if (attempt.SubmittedAt is not null || attempt.Assignment.CancelledAt is not null)
            return new SaveAnswerResult(SaveOutcome.Closed, AttemptId: attempt.Id);

        var now = DateTime.UtcNow;
        if (attempt.DeadlineAt is { } deadline && now > deadline.AddSeconds(AssessmentRules.DeadlineGraceSeconds))
        {
            await SubmitAsync(attempt.Id, userId, auto: true, ct);
            return new SaveAnswerResult(SaveOutcome.Closed, AttemptId: attempt.Id);
        }

        var question = await _context.AssessmentAttemptQuestions
            .FirstOrDefaultAsync(q => q.Id == request.QuestionId && q.AttemptId == attempt.Id, ct);
        if (question is null) return new SaveAnswerResult(SaveOutcome.Invalid);

        if (request.PartId is int partId)
        {
            var part = await _context.AssessmentAttemptParts
                .Include(p => p.Options)
                .FirstOrDefaultAsync(p => p.Id == partId && p.AttemptQuestionId == question.Id, ct);
            if (part is null || !ApplyAnswer(part, request))
                return new SaveAnswerResult(SaveOutcome.Invalid);
        }
        if (request.Flagged is bool flagged)
            question.IsFlagged = flagged;
        if (request.CurrentIndex is int index)
            attempt.CurrentIndex = Math.Clamp(index, 0, Math.Max(0, attempt.TotalCount - 1));

        await _context.SaveChangesAsync(ct);
        return new SaveAnswerResult(SaveOutcome.Saved, AssessmentProgress.RemainingSeconds(attempt.DeadlineAt, now), attempt.Id);
    }

    /// <summary>
    /// Applies one part's answer. Options must belong to the part; single / true-false / the choice
    /// half of choice+justification take at most one. Numbers are normalized (Arabic-Indic digits,
    /// "," decimals) — an unreadable number is refused. Text is stored as typed (plain text; it is
    /// HTML-encoded wherever it is shown) up to the part's MaxChars.
    /// </summary>
    private static bool ApplyAnswer(AssessmentAttemptPart part, ExamSaveRequest request)
    {
        if (request.OptionIds is { } ids)
        {
            if (!AssessmentScoring.HasOptions(part.Type)) return false;
            var chosen = ids.Distinct().ToList();
            if (chosen.Any(id => part.Options.All(o => o.Id != id))) return false;
            if (part.Type != AssessmentPartType.MultipleChoice && chosen.Count > 1) return false;
            foreach (var o in part.Options)
                o.IsSelected = chosen.Contains(o.Id);
        }
        if (request.Numeric is not null)
        {
            if (part.Type != AssessmentPartType.Numeric) return false;
            if (string.IsNullOrWhiteSpace(request.Numeric)) part.NumericValue = null;
            else if (AssessmentScoring.ParseNumber(request.Numeric) is decimal value && Math.Abs(value) < 100_000_000_000_000m) part.NumericValue = value;
            else return false;
        }
        if (request.Written is not null)
        {
            if (part.Type is not (AssessmentPartType.Written or AssessmentPartType.ChoiceWithJustification)) return false;
            var text = request.Written.Replace("\r\n", "\n");
            if (text.Length > part.MaxChars) return false;
            part.WrittenText = string.IsNullOrWhiteSpace(text) ? null : text;
        }
        return true;
    }

    // ------------------------------------------------------------------ submit / grade

    public async Task<AssessmentAttempt?> SubmitAsync(int attemptId, string userId, bool auto, CancellationToken ct = default)
    {
        var owned = await _context.AssessmentAttempts.AnyAsync(t => t.Id == attemptId && t.Assignment.AssignedToUserId == userId, ct);
        if (!owned) return null;
        var attempt = await _outcomes.LoadAsync(attemptId, ct);
        if (attempt is null) return null;
        if (attempt.SubmittedAt is not null) return attempt; // idempotent (double click / sweep raced)

        var now = DateTime.UtcNow;
        // The client's own "time's up" submit and a late manual submit both count as automatic.
        var timedOut = attempt.DeadlineAt is { } d && now >= d.AddSeconds(-5);
        var late = attempt.DeadlineAt is { } d2 && now > d2.AddSeconds(AssessmentRules.DeadlineGraceSeconds);
        await GradeOnSubmitAsync(attempt, (auto && timedOut) || late, now, ct);
        return attempt;
    }

    public async Task FinalizeExpiredAsync(string? userId = null, int? assessmentId = null, CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddSeconds(-AssessmentRules.DeadlineGraceSeconds);
        var query = _context.AssessmentAttempts
            .Where(t => t.SubmittedAt == null && t.DeadlineAt != null && t.DeadlineAt < cutoff);
        if (userId is not null) query = query.Where(t => t.Assignment.AssignedToUserId == userId);
        if (assessmentId is not null) query = query.Where(t => t.Assignment.AssessmentId == assessmentId);

        var expiredIds = await query.Select(t => t.Id).ToListAsync(ct);
        foreach (var id in expiredIds)
        {
            try
            {
                var attempt = await _outcomes.LoadAsync(id, ct);
                if (attempt is null || attempt.SubmittedAt is not null) continue;
                await GradeOnSubmitAsync(attempt, autoSubmitted: true, DateTime.UtcNow, ct);
            }
            catch (Exception ex) { _logger.LogError(ex, "Auto-submit of attempt {AttemptId} failed", id); }
        }
    }

    private async Task GradeOnSubmitAsync(AssessmentAttempt attempt, bool autoSubmitted, DateTime now, CancellationToken ct)
    {
        foreach (var part in attempt.Questions.SelectMany(q => q.Parts))
            AssessmentScoring.AutoGrade(part);

        attempt.AutoSubmitted = autoSubmitted;
        // A swept attempt "ended" at its deadline (time taken = the full limit, not when someone looked).
        attempt.SubmittedAt = autoSubmitted && attempt.DeadlineAt is { } deadline && deadline < now ? deadline : now;
        attempt.TotalCount = attempt.Questions.Count;
        attempt.MaxPoints = attempt.Questions.Sum(q => q.Points);

        var manualParts = attempt.Questions.SelectMany(q => q.Parts).Count(p => AssessmentScoring.IsManual(p.Type));
        if (manualParts > 0)
        {
            attempt.Status = AssessmentAttemptStatus.AwaitingGrading;
            attempt.TotalPoints = attempt.Questions.SelectMany(q => q.Parts).Sum(p => p.AwardedPoints ?? p.ChoiceAwardedPoints ?? 0);
            attempt.Passed = false;
            await _context.SaveChangesAsync(ct);
            await NotifyGradersAsync(attempt, manualParts, ct);
        }
        else
        {
            await _outcomes.FinalizeAsync(attempt, graderUserId: null, takerJustSubmitted: !autoSubmitted, ct);
        }

        // Completing the latest occurrence of a recurring series creates the next one.
        await _assignments.TopUpAsync(attempt.Assignment.AssignedToUserId, ct);
    }

    /// <summary>«… سلّم امتحان «X» — محتاج تصحيح يدوي» to whoever assigned it and every Quality Manager (stored in Arabic).</summary>
    private async Task NotifyGradersAsync(AssessmentAttempt attempt, int manualParts, CancellationToken ct)
    {
        try
        {
            var assignment = attempt.Assignment;
            var taker = await _userManager.FindByIdAsync(assignment.AssignedToUserId);
            var branch = assignment.BranchIdSnapshot is int b
                ? await _context.Branches.Where(x => x.Id == b).Select(x => x.Name).FirstOrDefaultAsync(ct)
                : null;
            var who = branch is null ? taker?.FullName : $"{taker?.FullName} ({branch})";
            var message = $"{who} سلّم امتحان «{assignment.Assessment.Name}» — محتاج تصحيح يدوي ({manualParts.ToString(CultureInfo.InvariantCulture)} أجزاء مكتوبة)";

            // 2026-10-09 (positions plan, phase 2): the holders of ManageAssessments (who grade) — was the QM role.
            // NOTE: seeded, this adds «مدير التشغيل» (who can grade today too) to the recipients.
            var recipients = (await _permissions.UsersHoldingAsync(Policies.ManageAssessments, ct))
                .Where(u => u.IsActive).Select(u => u.Id)
                .Append(assignment.AssignedByUserId)
                .Distinct()
                .Select(id => (id, message, assignment.Id))
                .ToList();
            await _notifications.NotifyManyAsync(recipients, NotificationEntityType.AssessmentAssignment, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not notify the graders of attempt {AttemptId}", attempt.Id);
        }
    }

    // ------------------------------------------------------------------ exam view

    public async Task<ExamViewModel?> BuildExamAsync(int attemptId, string userId, CancellationToken ct = default)
    {
        var attempt = await _context.AssessmentAttempts.AsNoTracking()
            .Where(t => t.Id == attemptId && t.Assignment.AssignedToUserId == userId && t.SubmittedAt == null)
            .Select(t => new
            {
                t.Id,
                t.AssignmentId,
                t.AttemptNumber,
                t.DeadlineAt,
                t.CurrentIndex,
                t.MaxPoints,
                ExamName = UiLanguage.IsEnglish && t.Assignment.Assessment.NameEn != null ? t.Assignment.Assessment.NameEn : t.Assignment.Assessment.Name,
                t.Assignment.Assessment.MaxAttempts,
                t.Assignment.Assessment.PassingPercent,
                BranchName = t.Assignment.BranchSnapshot == null ? null
                    : (UiLanguage.IsEnglish && t.Assignment.BranchSnapshot.NameEn != null ? t.Assignment.BranchSnapshot.NameEn : t.Assignment.BranchSnapshot.Name)
            })
            .FirstOrDefaultAsync(ct);
        if (attempt is null) return null;

        var sections = await _context.AssessmentAttemptSections.AsNoTracking()
            .Where(s => s.AttemptId == attemptId)
            .OrderBy(s => s.Order)
            .Select(s => new { s.Id, s.NameSnapshot, s.NameEnSnapshot })
            .ToListAsync(ct);

        // The answer key (IsCorrect, numeric answer/tolerance, rubric, model answers) is deliberately
        // NOT selected — it never leaves the server before the result is released.
        var questions = await _context.AssessmentAttemptQuestions.AsNoTracking()
            .Where(q => q.AttemptId == attemptId)
            .OrderBy(q => q.Order)
            .Select(q => new
            {
                q.Id,
                q.AttemptSectionId,
                q.CategoryNameSnapshot,
                q.CategoryNameEnSnapshot,
                q.StemSnapshot,
                q.StemEnSnapshot,
                q.ImagePathSnapshot,
                q.Points,
                q.IsFlagged,
                Parts = q.Parts.OrderBy(p => p.Order).Select(p => new
                {
                    p.Id,
                    p.Label,
                    p.PromptSnapshot,
                    p.PromptEnSnapshot,
                    p.Type,
                    p.Points,
                    p.IsRedLine,
                    p.Unit,
                    p.UnitEn,
                    p.MaxChars,
                    p.NumericValue,
                    p.WrittenText,
                    Options = p.Options.OrderBy(o => o.Order).Select(o => new { o.Id, o.TextSnapshot, o.TextEnSnapshot, o.IsSelected }).ToList()
                }).ToList()
            })
            .AsSplitQuery()
            .ToListAsync(ct);

        var sectionIndex = sections.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var user = await _userManager.FindByIdAsync(userId);
        return new ExamViewModel
        {
            AttemptId = attempt.Id,
            AssignmentId = attempt.AssignmentId,
            ExamName = attempt.ExamName,
            TakerName = user?.FullName ?? string.Empty,
            BranchName = attempt.BranchName,
            AttemptNumber = attempt.AttemptNumber,
            MaxAttempts = attempt.MaxAttempts,
            PassingPercent = attempt.PassingPercent,
            MaxPoints = attempt.MaxPoints,
            RemainingSeconds = AssessmentProgress.RemainingSeconds(attempt.DeadlineAt, DateTime.UtcNow),
            CurrentIndex = attempt.CurrentIndex,
            Sections = sections.Select((s, i) => new ExamSectionView { Index = i, Name = UiLanguage.Pick(s.NameSnapshot, s.NameEnSnapshot) }).ToList(),
            Questions = questions.Select(q =>
            {
                var si = sectionIndex.GetValueOrDefault(q.AttemptSectionId);
                return new ExamQuestionView
                {
                    Id = q.Id,
                    SectionIndex = si,
                    SectionName = UiLanguage.Pick(sections[si].NameSnapshot, sections[si].NameEnSnapshot),
                    CategoryName = UiLanguage.Pick(q.CategoryNameSnapshot, q.CategoryNameEnSnapshot),
                    Stem = UiLanguage.Pick(q.StemSnapshot, q.StemEnSnapshot),
                    ImageUrl = q.ImagePathSnapshot,
                    Kind = AssessmentScoring.KindOf(q.Parts.Select(p => p.Type).ToList()),
                    Points = q.Points,
                    IsFlagged = q.IsFlagged,
                    Parts = q.Parts.Select(p => new ExamPartView
                    {
                        Id = p.Id,
                        Label = p.Label,
                        Prompt = p.PromptSnapshot is null ? null : UiLanguage.Pick(p.PromptSnapshot, p.PromptEnSnapshot),
                        Type = p.Type,
                        Points = p.Points,
                        IsRedLine = p.IsRedLine,
                        Unit = p.Unit is null ? null : UiLanguage.Pick(p.Unit, p.UnitEn),
                        MaxChars = p.MaxChars,
                        NumericText = p.NumericValue?.ToString("0.####", CultureInfo.InvariantCulture),
                        WrittenText = p.WrittenText,
                        Options = p.Options.Select(o => new ExamOptionView { Id = o.Id, Text = UiLanguage.Pick(o.TextSnapshot, o.TextEnSnapshot), IsSelected = o.IsSelected }).ToList()
                    }).ToList()
                };
            }).ToList()
        };
    }
}
