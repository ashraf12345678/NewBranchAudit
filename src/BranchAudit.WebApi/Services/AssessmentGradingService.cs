using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-02 (v2): manual grading of Written / ChoiceWithJustification parts («تصحيح الإجابات المكتوبة»,
/// mockup 6) — ManageAssessments only (enforced by AssessmentResultsController). Everything reads the
/// attempt snapshot. Saving is per PART (partial grading is never lost); a part counts as graded once
/// every rubric item has its points. «اعتماد وإصدار النتيجة» computes the final result
/// (AssessmentOutcomeService) → Graded, and Released at once when the exam shows results immediately.
/// Grading can be reopened only before release; after release it is read-only. GradedByUserId /
/// GradedAt record who closed the grading.
/// </summary>
public interface IAssessmentGradingService
{
    Task<int> QueueCountAsync(CancellationToken ct = default);
    Task<GradingQueueViewModel> BuildQueueAsync(CancellationToken ct = default);
    Task<GradingViewModel?> BuildAsync(int attemptId, int? partId, CancellationToken ct = default);

    /// <summary>Saves one part's rubric points (or the single value when it has no rubric), the grader's
    /// red-line toggle and the attempt comment. Null = saved; otherwise the (localized) error.</summary>
    Task<string?> SavePartAsync(int attemptId, int partId, IReadOnlyDictionary<int, decimal?> rubricPoints, decimal? singleValue,
        bool redLineFailed, string? comment, CancellationToken ct = default);

    /// <summary>2026-10-03: AJAX save of ONE rubric item's points (a score-button click on the Grade page) —
    /// same validation as SavePartAsync; the red-line toggle and the comment are left untouched.</summary>
    Task<string?> SaveRubricItemAsync(int attemptId, int partId, int itemId, decimal? points, CancellationToken ct = default);

    Task<string?> CompleteAsync(int attemptId, string graderUserId, CancellationToken ct = default);
    Task<string?> ReopenAsync(int attemptId, CancellationToken ct = default);
}

public class AssessmentGradingService : IAssessmentGradingService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAssessmentOutcomeService _outcomes;

    public AssessmentGradingService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IAssessmentOutcomeService outcomes)
    {
        _context = context;
        _userManager = userManager;
        _outcomes = outcomes;
    }

    private IQueryable<AssessmentAttempt> Queue() =>
        _context.AssessmentAttempts.Where(t => t.Status == AssessmentAttemptStatus.AwaitingGrading && t.Assignment.CancelledAt == null);

    public Task<int> QueueCountAsync(CancellationToken ct = default) => Queue().CountAsync(ct);

    public async Task<GradingQueueViewModel> BuildQueueAsync(CancellationToken ct = default)
    {
        var rows = await Queue().AsNoTracking()
            .OrderBy(t => t.SubmittedAt)
            .Select(t => new
            {
                t.Id,
                t.Assignment.AssignedToUserId,
                SubmittedAt = t.SubmittedAt!.Value,
                ExamName = UiLanguage.IsEnglish && t.Assignment.Assessment.NameEn != null ? t.Assignment.Assessment.NameEn : t.Assignment.Assessment.Name,
                BranchName = t.Assignment.BranchSnapshot == null ? null
                    : (UiLanguage.IsEnglish && t.Assignment.BranchSnapshot.NameEn != null ? t.Assignment.BranchSnapshot.NameEn : t.Assignment.BranchSnapshot.Name),
                ToGrade = t.Questions.SelectMany(q => q.Parts).Count(p => p.Type == AssessmentPartType.Written || p.Type == AssessmentPartType.ChoiceWithJustification),
                Graded = t.Questions.SelectMany(q => q.Parts).Count(p => (p.Type == AssessmentPartType.Written || p.Type == AssessmentPartType.ChoiceWithJustification) && p.AwardedPoints != null)
            })
            .ToListAsync(ct);
        var userIds = rows.Select(r => r.AssignedToUserId).Distinct().ToList();
        var names = await _userManager.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new GradingQueueViewModel
        {
            Rows = rows.Select(r => new GradingQueueRow
            {
                AttemptId = r.Id,
                UserName = names.GetValueOrDefault(r.AssignedToUserId) ?? string.Empty,
                BranchName = r.BranchName,
                ExamName = r.ExamName,
                SubmittedAtLocal = AppClock.ToBusinessTime(r.SubmittedAt),
                PartsToGrade = r.ToGrade,
                PartsGraded = r.Graded
            }).ToList()
        };
    }

    public async Task<GradingViewModel?> BuildAsync(int attemptId, int? partId, CancellationToken ct = default)
    {
        var attempt = await _context.AssessmentAttempts.AsNoTracking()
            .Include(t => t.Assignment).ThenInclude(a => a.Assessment)
            .Include(t => t.Assignment).ThenInclude(a => a.BranchSnapshot)
            .Include(t => t.Sections)
            .Include(t => t.Questions).ThenInclude(q => q.Parts).ThenInclude(p => p.Options)
            .Include(t => t.Questions).ThenInclude(q => q.Parts).ThenInclude(p => p.RubricItems)
            .AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Id == attemptId && t.SubmittedAt != null, ct);
        if (attempt is null) return null;

        var taker = await _userManager.FindByIdAsync(attempt.Assignment.AssignedToUserId);
        var questions = attempt.Questions.OrderBy(q => q.Order).ToList();
        var allParts = questions.SelectMany(q => q.Parts).ToList();
        var autoParts = allParts.Where(p => !AssessmentScoring.IsManual(p.Type)).ToList();
        var sectionNames = attempt.Sections.ToDictionary(s => s.Id, s => UiLanguage.Pick(s.NameSnapshot, s.NameEnSnapshot));

        var manual = questions
            .SelectMany((q, qi) => q.Parts.OrderBy(p => p.Order).Where(p => AssessmentScoring.IsManual(p.Type)).Select(p => (Q: q, Number: qi + 1, P: p)))
            .ToList();

        var vm = new GradingViewModel
        {
            AttemptId = attempt.Id,
            AssessmentId = attempt.Assignment.AssessmentId,
            UserName = taker?.FullName ?? string.Empty,
            BranchName = attempt.Assignment.BranchSnapshot is { } b ? UiLanguage.Pick(b.Name, b.NameEn) : null,
            ExamName = UiLanguage.Pick(attempt.Assignment.Assessment.Name, attempt.Assignment.Assessment.NameEn),
            Status = attempt.Status,
            ShowResultImmediately = attempt.Assignment.Assessment.ShowResultImmediately,
            AutoPoints = autoParts.Sum(p => p.AwardedPoints ?? 0) + manual.Sum(m => m.P.ChoiceAwardedPoints ?? 0),
            AutoMax = autoParts.Sum(p => p.Points) + manual.Sum(m => m.P.ChoicePoints ?? 0),
            RunningTotal = allParts.Sum(p => p.AwardedPoints ?? p.ChoiceAwardedPoints ?? 0),
            MaxPoints = attempt.MaxPoints,
            Remaining = manual.Count(m => m.P.AwardedPoints is null),
            GraderComment = attempt.GraderComment,
            GradingQueueCount = await QueueCountAsync(ct),
            Parts = manual.Select(m => new GradingPartItem
            {
                PartId = m.P.Id,
                Reference = AssessmentQuestion.FormatReference(m.Q.SourceQuestionId),
                QuestionNumber = m.Number,
                Label = m.P.Label,
                ShortTitle = Shorten(m.P.PromptSnapshot is { Length: > 0 } pr ? UiLanguage.Pick(pr, m.P.PromptEnSnapshot) : UiLanguage.Pick(m.Q.StemSnapshot, m.Q.StemEnSnapshot), 40),
                SectionName = sectionNames.GetValueOrDefault(m.Q.AttemptSectionId) ?? string.Empty,
                Type = m.P.Type,
                Points = m.P.Points,
                AwardedPoints = m.P.AwardedPoints,
                IsRedLine = m.P.IsRedLine,
                RedLineFailed = m.P.RedLineFailed
            }).ToList()
        };
        if (vm.Parts.Count == 0) return vm;

        // the requested part, else the first one still waiting, else the first
        var index = partId is int pid ? vm.Parts.FindIndex(p => p.PartId == pid) : -1;
        if (index < 0) index = Math.Max(0, vm.Parts.FindIndex(p => !p.IsGraded));
        vm.CurrentIndex = index;
        var (q0, _, p0) = manual[index];
        var current = vm.Parts[index];
        vm.Current = current; // the view reads Model.Current — without this it always showed «مفيهاش أجزاء محتاجة تصحيح يدوي»
        current.Stem = UiLanguage.Pick(q0.StemSnapshot, q0.StemEnSnapshot);
        current.ImageUrl = q0.ImagePathSnapshot;
        current.Prompt = p0.PromptSnapshot is null ? null : UiLanguage.Pick(p0.PromptSnapshot, p0.PromptEnSnapshot);
        current.WrittenText = p0.WrittenText;
        current.ModelAnswer = p0.ModelAnswer is null ? null : UiLanguage.Pick(p0.ModelAnswer, p0.ModelAnswerEn);
        if (p0.Type == AssessmentPartType.ChoiceWithJustification)
        {
            current.ChoicePoints = p0.ChoicePoints;
            current.ChoiceAwardedPoints = p0.ChoiceAwardedPoints;
            current.ChosenOption = p0.Options.Where(o => o.IsSelected).Select(o => UiLanguage.Pick(o.TextSnapshot, o.TextEnSnapshot)).FirstOrDefault();
            current.CorrectOption = p0.Options.Where(o => o.IsCorrect).Select(o => UiLanguage.Pick(o.TextSnapshot, o.TextEnSnapshot)).FirstOrDefault();
        }
        current.Rubric = p0.RubricItems.OrderBy(r => r.Order).Select(r => new GradingRubricItem
        {
            Id = r.Id,
            Text = UiLanguage.Pick(r.TextSnapshot, r.TextEnSnapshot),
            ModelAnswer = r.ModelAnswer is null ? null : UiLanguage.Pick(r.ModelAnswer, r.ModelAnswerEn),
            Points = r.Points,
            AwardedPoints = r.AwardedPoints
        }).ToList();
        return vm;
    }

    public async Task<string?> SavePartAsync(int attemptId, int partId, IReadOnlyDictionary<int, decimal?> rubricPoints, decimal? singleValue,
        bool redLineFailed, string? comment, CancellationToken ct = default)
    {
        var attempt = await _context.AssessmentAttempts.FirstOrDefaultAsync(t => t.Id == attemptId, ct);
        if (attempt is null) return UiText.T("المحاولة غير موجودة.");
        if (attempt.Status != AssessmentAttemptStatus.AwaitingGrading)
            return attempt.Status == AssessmentAttemptStatus.Released
                ? UiText.T("النتيجة اتعتمدت — التصحيح بقى للقراءة بس.")
                : UiText.T("التصحيح مقفول — افتحه تاني الأول.");

        var part = await _context.AssessmentAttemptParts
            .Include(p => p.RubricItems)
            .FirstOrDefaultAsync(p => p.Id == partId && p.AttemptQuestion.AttemptId == attemptId, ct);
        if (part is null || !AssessmentScoring.IsManual(part.Type)) return UiText.T("الجزء ده مش محتاج تصحيح يدوي.");

        if (part.RubricItems.Count > 0)
        {
            foreach (var item in part.RubricItems)
            {
                if (!rubricPoints.TryGetValue(item.Id, out var value)) continue;
                if (value is decimal v && (v < 0 || v > item.Points || !AssessmentScoring.IsValidStep(v)))
                    return UiText.T("درجة «{0}» لازم تكون من 0 لـ {1} بخطوة 0.5.", item.TextSnapshot, AssessmentLabels.Points(item.Points));
                item.AwardedPoints = value;
            }
            AssessmentScoring.ApplyRubric(part);
        }
        else
        {
            // Shouldn't happen (the editor requires rubric items) — a single 0..max value instead.
            var max = part.Points - (part.ChoicePoints ?? 0);
            if (singleValue is decimal v && (v < 0 || v > max || !AssessmentScoring.IsValidStep(v)))
                return UiText.T("الدرجة لازم تكون من 0 لـ {0} بخطوة 0.5.", AssessmentLabels.Points(max));
            part.AwardedPoints = singleValue is decimal s ? (part.ChoiceAwardedPoints ?? 0) + s : null;
        }

        // A wrong choice on a red-line choice+justification part is a failure the grader can't undo.
        var autoFailure = part.Type == AssessmentPartType.ChoiceWithJustification && part.IsRedLine && (part.ChoiceAwardedPoints ?? 0) < (part.ChoicePoints ?? 0);
        part.RedLineFailed = part.IsRedLine && (autoFailure || redLineFailed);
        part.UpdatedAt = DateTime.UtcNow;

        if (comment is not null)
            attempt.GraderComment = string.IsNullOrWhiteSpace(comment) ? null : (comment.Trim().Length > 2000 ? comment.Trim()[..2000] : comment.Trim());
        await _context.SaveChangesAsync(ct);

        // running total for the lists (final numbers come from AssessmentScoring at the end)
        attempt.TotalPoints = await _context.AssessmentAttemptParts
            .Where(p => p.AttemptQuestion.AttemptId == attemptId)
            .SumAsync(p => p.AwardedPoints ?? p.ChoiceAwardedPoints ?? 0, ct);
        await _context.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> SaveRubricItemAsync(int attemptId, int partId, int itemId, decimal? points, CancellationToken ct = default)
    {
        var attempt = await _context.AssessmentAttempts.FirstOrDefaultAsync(t => t.Id == attemptId, ct);
        if (attempt is null) return UiText.T("المحاولة غير موجودة.");
        if (attempt.Status != AssessmentAttemptStatus.AwaitingGrading)
            return attempt.Status == AssessmentAttemptStatus.Released
                ? UiText.T("النتيجة اتعتمدت — التصحيح بقى للقراءة بس.")
                : UiText.T("التصحيح مقفول — افتحه تاني الأول.");

        var part = await _context.AssessmentAttemptParts
            .Include(p => p.RubricItems)
            .FirstOrDefaultAsync(p => p.Id == partId && p.AttemptQuestion.AttemptId == attemptId, ct);
        if (part is null || !AssessmentScoring.IsManual(part.Type)) return UiText.T("الجزء ده مش محتاج تصحيح يدوي.");
        var item = part.RubricItems.FirstOrDefault(r => r.Id == itemId);
        if (item is null) return UiText.T("الجزء ده مش محتاج تصحيح يدوي.");
        if (points is decimal v && (v < 0 || v > item.Points || !AssessmentScoring.IsValidStep(v)))
            return UiText.T("درجة «{0}» لازم تكون من 0 لـ {1} بخطوة 0.5.", item.TextSnapshot, AssessmentLabels.Points(item.Points));

        item.AwardedPoints = points;
        AssessmentScoring.ApplyRubric(part);
        part.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);

        // running total for the lists — same as SavePartAsync
        attempt.TotalPoints = await _context.AssessmentAttemptParts
            .Where(p => p.AttemptQuestion.AttemptId == attemptId)
            .SumAsync(p => p.AwardedPoints ?? p.ChoiceAwardedPoints ?? 0, ct);
        await _context.SaveChangesAsync(ct);
        return null;
    }

    public async Task<string?> CompleteAsync(int attemptId, string graderUserId, CancellationToken ct = default)
    {
        var attempt = await _outcomes.LoadAsync(attemptId, ct);
        if (attempt is null) return UiText.T("المحاولة غير موجودة.");
        if (attempt.Status != AssessmentAttemptStatus.AwaitingGrading) return UiText.T("المحاولة دي مش بانتظار التصحيح.");
        var missing = attempt.Questions.SelectMany(q => q.Parts).Count(p => AssessmentScoring.IsManual(p.Type) && p.AwardedPoints is null);
        if (missing > 0) return UiText.T("لسه فاضل {0} أجزاء من غير تصحيح.", missing);

        await _outcomes.FinalizeAsync(attempt, graderUserId, takerJustSubmitted: false, ct);
        return null;
    }

    public async Task<string?> ReopenAsync(int attemptId, CancellationToken ct = default)
    {
        var attempt = await _context.AssessmentAttempts.FirstOrDefaultAsync(t => t.Id == attemptId, ct);
        if (attempt is null) return UiText.T("المحاولة غير موجودة.");
        if (attempt.Status != AssessmentAttemptStatus.Graded) return UiText.T("التصحيح ينفع يتفتح تاني بس قبل اعتماد النتيجة.");
        var hasManual = await _context.AssessmentAttemptParts.AnyAsync(p => p.AttemptQuestion.AttemptId == attemptId
            && (p.Type == AssessmentPartType.Written || p.Type == AssessmentPartType.ChoiceWithJustification), ct);
        if (!hasManual) return UiText.T("المحاولة دي اتصححت تلقائيًا بالكامل.");

        attempt.Status = AssessmentAttemptStatus.AwaitingGrading;
        attempt.Passed = false;
        attempt.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);
        return null;
    }

    private static string Shorten(string text, int max)
    {
        var line = text.Replace('\n', ' ').Trim();
        return line.Length <= max ? line : line[..max].TrimEnd() + "…";
    }
}
