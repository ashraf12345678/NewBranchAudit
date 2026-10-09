using System.Globalization;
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
/// 2026-10-02: Employee Assessments — read models for the taker's screens («تقييماتي», the result page,
/// the BranchHome card) and the QM's read-only attempt review. Everything comes from the attempt
/// snapshots (never the live bank), so editing/deactivating a question never changes an old result.
/// An unreleased result is never put into the taker's model at all (not just hidden in the view).
/// v2: points, sections (with red-line failures), bands, the grader's comment, per-part review.
/// </summary>
public interface IAssessmentReadService
{
    Task<ExamResultViewModel?> BuildResultAsync(int attemptId, string? userId, bool managerView, CancellationToken ct = default);
    Task<MyAssessmentsViewModel> BuildHistoryAsync(string userId, string? tab, CancellationToken ct = default);
    Task<BranchAssessmentsCard> BuildHomeCardAsync(string userId, CancellationToken ct = default);
}

public class AssessmentReadService : IAssessmentReadService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public AssessmentReadService(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    public async Task<ExamResultViewModel?> BuildResultAsync(int attemptId, string? userId, bool managerView, CancellationToken ct = default)
    {
        var attempt = await _context.AssessmentAttempts.AsNoTracking()
            .Where(t => t.Id == attemptId && t.SubmittedAt != null && (managerView || t.Assignment.AssignedToUserId == userId))
            .Select(t => new
            {
                t.Id,
                t.AssignmentId,
                t.Assignment.AssessmentId,
                t.AttemptNumber,
                t.Status,
                t.StartedAt,
                SubmittedAt = t.SubmittedAt!.Value,
                t.AutoSubmitted,
                t.CorrectCount,
                t.TotalCount,
                t.TotalPoints,
                t.MaxPoints,
                t.ScorePercent,
                t.Passed,
                t.RedLineFailed,
                t.BandLabel,
                t.BandLabelEn,
                t.BandTone,
                t.BandRequiresRetake,
                t.GraderComment,
                t.GradedByUserId,
                t.TrainingTaskId,
                t.ResultReleasedAt,
                t.Assignment.AssignedToUserId,
                ExamName = UiLanguage.IsEnglish && t.Assignment.Assessment.NameEn != null ? t.Assignment.Assessment.NameEn : t.Assignment.Assessment.Name,
                t.Assignment.Assessment.PassingPercent,
                t.Assignment.Assessment.MaxAttempts,
                t.Assignment.Assessment.ShowAnswersAfterSubmit,
                BranchName = t.Assignment.BranchSnapshot == null ? null
                    : (UiLanguage.IsEnglish && t.Assignment.BranchSnapshot.NameEn != null ? t.Assignment.BranchSnapshot.NameEn : t.Assignment.BranchSnapshot.Name)
            })
            .FirstOrDefaultAsync(ct);
        if (attempt is null) return null;

        var taker = await _userManager.FindByIdAsync(attempt.AssignedToUserId);
        var fullName = taker?.FullName ?? string.Empty;
        var graded = attempt.Status is AssessmentAttemptStatus.Graded or AssessmentAttemptStatus.Released;
        var vm = new ExamResultViewModel
        {
            AttemptId = attempt.Id,
            AssignmentId = attempt.AssignmentId,
            AssessmentId = attempt.AssessmentId,
            ExamName = attempt.ExamName,
            TakerName = fullName,
            TakerFirstName = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty,
            BranchName = attempt.BranchName,
            SubmittedAtLocal = AppClock.ToBusinessTime(attempt.SubmittedAt),
            Status = attempt.Status,
            // the QM sees a graded result before release; nobody sees a score before grading is done
            IsReleased = attempt.ResultReleasedAt is not null || (managerView && graded),
            PassingPercent = attempt.PassingPercent,
            AttemptNumber = attempt.AttemptNumber,
            MaxAttempts = attempt.MaxAttempts,
            AutoSubmitted = attempt.AutoSubmitted,
            Duration = AssessmentProgress.Duration(attempt.SubmittedAt - attempt.StartedAt),
            IsManagerView = managerView
        };

        if (!managerView)
        {
            var progress = (await AssessmentProgress.LoadAsync(_context.AssessmentAssignments.Where(a => a.Id == attempt.AssignmentId), ct)).First();
            var blocked = progress.StartBlockedReason(AppClock.Today, DateTime.UtcNow);
            vm.HasAttemptsLeft = progress.IsOpen;
            vm.CanRetry = progress.IsOpen && blocked is null && !progress.AnyPassed;
            vm.RetryBlockedReason = progress.IsOpen && !progress.AnyPassed ? blocked : null;
        }

        if (!vm.IsReleased && !managerView)
            return vm; // no score, sections, bands or answers until graded AND released

        // ---- everything below: released (or the QM's review) ----
        vm.ShowReview = managerView || attempt.ShowAnswersAfterSubmit;
        if (graded)
        {
            vm.TotalPoints = attempt.TotalPoints;
            vm.MaxPoints = attempt.MaxPoints;
            vm.ScorePercent = attempt.ScorePercent;
            vm.Passed = attempt.Passed;
            vm.RedLineFailed = attempt.RedLineFailed;
            vm.CorrectCount = attempt.CorrectCount;
            vm.TotalCount = attempt.TotalCount;
            vm.BandLabel = attempt.BandLabel is null ? null : UiLanguage.Pick(attempt.BandLabel, attempt.BandLabelEn);
            vm.BandTone = attempt.BandTone;
            vm.BandRequiresRetake = attempt.BandRequiresRetake;
            vm.GraderComment = attempt.GraderComment;
            vm.TrainingTaskId = attempt.TrainingTaskId;
            if (attempt.GradedByUserId is not null)
                vm.GraderName = (await _userManager.FindByIdAsync(attempt.GradedByUserId))?.FullName;

            var bands = await _context.AssessmentResultBands.AsNoTracking()
                .Where(b => b.AssessmentId == attempt.AssessmentId)
                .OrderByDescending(b => b.MinPercent)
                .ToListAsync(ct);
            vm.Bands = bands.Select(b => new ResultBandCard
            {
                MinPercent = b.MinPercent,
                MaxPercent = b.MaxPercent,
                Label = UiLanguage.Pick(b.Label, b.LabelEn),
                Description = b.Description is null ? null : UiLanguage.Pick(b.Description, b.DescriptionEn),
                Tone = b.Tone,
                IsMine = b.Label == attempt.BandLabel
            }).ToList();
        }

        var sections = await _context.AssessmentAttemptSections.AsNoTracking()
            .Where(s => s.AttemptId == attemptId)
            .OrderBy(s => s.Order)
            .ToListAsync(ct);
        var questions = await _context.AssessmentAttemptQuestions.AsNoTracking()
            .Where(q => q.AttemptId == attemptId)
            .OrderBy(q => q.Order)
            .Include(q => q.Parts).ThenInclude(p => p.Options)
            .Include(q => q.Parts).ThenInclude(p => p.RubricItems)
            .AsSplitQuery()
            .ToListAsync(ct);
        var sectionName = sections.ToDictionary(s => s.Id, s => UiLanguage.Pick(s.NameSnapshot, s.NameEnSnapshot));

        if (graded)
        {
            vm.Sections = sections.Select(s =>
            {
                var score = s.Score ?? 0;
                var pct = AssessmentScoring.Percent(score, s.MaxPoints);
                return new ResultSectionRow
                {
                    Name = sectionName[s.Id],
                    Score = score,
                    MaxPoints = s.MaxPoints,
                    Percent = pct,
                    PassPercent = s.PassPercent,
                    MetMinimum = s.PassPercent is not int min || pct >= min,
                    RedLineFailed = s.RedLineFailed
                };
            }).ToList();
        }

        vm.RedLines = questions
            .SelectMany(q => q.Parts.Where(p => p.RedLineFailed).Select(p => (Q: q, P: p)))
            .Select(x => new ResultRedLineItem
            {
                Reference = AssessmentQuestion.FormatReference(x.Q.SourceQuestionId),
                Title = Shorten(x.P.PromptSnapshot is { Length: > 0 } pr ? UiLanguage.Pick(pr, x.P.PromptEnSnapshot) : UiLanguage.Pick(x.Q.StemSnapshot, x.Q.StemEnSnapshot), 90),
                SectionName = sectionName.GetValueOrDefault(x.Q.AttemptSectionId) ?? string.Empty,
                Label = x.P.Label,
                YourAnswer = vm.ShowReview ? YourAnswer(x.P) : null,
                CorrectAnswer = vm.ShowReview ? CorrectAnswer(x.P) : null
            })
            .ToList();

        if (vm.ShowReview)
        {
            vm.Review = questions.Select(q => new ResultReviewItem
            {
                Reference = AssessmentQuestion.FormatReference(q.SourceQuestionId),
                SectionName = sectionName.GetValueOrDefault(q.AttemptSectionId) ?? string.Empty,
                Stem = UiLanguage.Pick(q.StemSnapshot, q.StemEnSnapshot),
                ImageUrl = q.ImagePathSnapshot,
                Points = q.Points,
                Awarded = q.Parts.Sum(p => p.AwardedPoints ?? p.ChoiceAwardedPoints ?? 0),
                Explanation = q.ExplanationSnapshot is null ? null : UiLanguage.Pick(q.ExplanationSnapshot, q.ExplanationEnSnapshot),
                Parts = q.Parts.OrderBy(p => p.Order).Select(p => new ResultReviewPart
                {
                    Label = p.Label,
                    Prompt = p.PromptSnapshot is null ? null : UiLanguage.Pick(p.PromptSnapshot, p.PromptEnSnapshot),
                    Type = p.Type,
                    Points = p.Points,
                    Awarded = p.AwardedPoints ?? p.ChoiceAwardedPoints ?? 0,
                    IsRedLine = p.IsRedLine,
                    RedLineFailed = p.RedLineFailed,
                    Answered = AssessmentScoring.IsAnswered(p),
                    YourAnswer = YourAnswer(p),
                    CorrectAnswer = CorrectAnswer(p),
                    WrittenText = p.WrittenText,
                    ChoiceAwarded = p.Type == AssessmentPartType.ChoiceWithJustification ? p.ChoiceAwardedPoints : null,
                    ChoicePoints = p.ChoicePoints,
                    ModelAnswer = p.ModelAnswer is null ? null : UiLanguage.Pick(p.ModelAnswer, p.ModelAnswerEn),
                    Rubric = p.RubricItems.OrderBy(r => r.Order).Select(r => new ResultRubricRow
                    {
                        Text = UiLanguage.Pick(r.TextSnapshot, r.TextEnSnapshot),
                        Points = r.Points,
                        Awarded = r.AwardedPoints ?? 0,
                        ModelAnswer = r.ModelAnswer is null ? null : UiLanguage.Pick(r.ModelAnswer, r.ModelAnswerEn)
                    }).ToList()
                }).ToList()
            }).ToList();
        }

        return vm;
    }

    /// <summary>What the taker answered, as text (choices joined with " + ", a number with its unit).</summary>
    private static string? YourAnswer(AssessmentAttemptPart p) => p.Type switch
    {
        AssessmentPartType.Numeric => p.NumericValue is decimal v ? $"{v.ToString("0.####", CultureInfo.InvariantCulture)} {Unit(p)}".Trim() : null,
        AssessmentPartType.Written => null,
        _ => p.Options.Any(o => o.IsSelected)
            ? string.Join(" + ", p.Options.OrderBy(o => o.Order).Where(o => o.IsSelected).Select(o => UiLanguage.Pick(o.TextSnapshot, o.TextEnSnapshot)))
            : null
    };

    private static string? CorrectAnswer(AssessmentAttemptPart p) => p.Type switch
    {
        AssessmentPartType.Numeric => p.NumericAnswer is decimal a
            ? $"{a.ToString("0.####", CultureInfo.InvariantCulture)} {Unit(p)}".Trim()
              + (p.NumericTolerance > 0 ? $" (±{p.NumericTolerance.ToString("0.####", CultureInfo.InvariantCulture)})" : string.Empty)
            : null,
        AssessmentPartType.Written => null,
        _ => string.Join(" + ", p.Options.OrderBy(o => o.Order).Where(o => o.IsCorrect).Select(o => UiLanguage.Pick(o.TextSnapshot, o.TextEnSnapshot)))
    };

    private static string Unit(AssessmentAttemptPart p) => p.Unit is null ? string.Empty : UiLanguage.Pick(p.Unit, p.UnitEn);

    private static string Shorten(string text, int max)
    {
        var line = text.Replace('\n', ' ').Trim();
        return line.Length <= max ? line : line[..max].TrimEnd() + "…";
    }

    public async Task<MyAssessmentsViewModel> BuildHistoryAsync(string userId, string? tab, CancellationToken ct = default)
    {
        var today = AppClock.Today;
        var now = DateTime.UtcNow;
        var progresses = await AssessmentProgress.ForUserAsync(_context, userId, ct);

        var cards = progresses.Select(p =>
        {
            var state = p.State(today, now);
            var shown = p.BestReleased;
            return new MyAssessmentCard
            {
                AssignmentId = p.Id,
                ExamName = p.ExamName,
                State = state,
                AwaitingGrading = state == AssignmentState.PendingRelease && p.LatestSubmitted?.IsAwaitingGrading == true,
                IsLate = p.IsLate(today) && state is AssignmentState.NotStarted or AssignmentState.InProgress or AssignmentState.FailedCanRetry,
                DueDate = p.DueDate,
                AvailableFrom = p.AvailableFrom,
                QuestionCount = p.QuestionCount,
                TimeLimitMinutes = p.TimeLimitMinutes,
                AttemptsUsed = p.SubmittedCount,
                MaxAttempts = p.MaxAttempts,
                Score = state is AssignmentState.Passed or AssignmentState.Failed or AssignmentState.FailedCanRetry ? shown?.ScorePercent : null,
                BandLabel = state is AssignmentState.Passed or AssignmentState.Failed or AssignmentState.FailedCanRetry ? shown?.Band : null,
                BandTone = shown?.BandTone ?? AssessmentBandTone.Success,
                SubmittedAt = p.LatestSubmitted?.SubmittedAt,
                ResultAttemptId = p.LatestSubmitted?.Id
            };
        }).ToList();

        static int Rank(AssignmentState s) => s switch
        {
            AssignmentState.InProgress => 0,
            AssignmentState.NotStarted => 1,
            AssignmentState.FailedCanRetry => 2,
            AssignmentState.PendingRelease => 3,
            AssignmentState.Passed or AssignmentState.Failed => 4,
            _ => 5 // Upcoming
        };
        cards = cards
            .OrderBy(c => Rank(c.State))
            .ThenBy(c => Rank(c.State) <= 2 ? c.DueDate.DayNumber : 0)
            .ThenByDescending(c => c.SubmittedAt)
            .ThenBy(c => c.AvailableFrom)
            .ToList();

        bool IsRequired(MyAssessmentCard c) => c.State is AssignmentState.NotStarted or AssignmentState.InProgress or AssignmentState.FailedCanRetry;
        bool IsFailed(MyAssessmentCard c) => c.State is AssignmentState.Failed or AssignmentState.FailedCanRetry;
        var vm = new MyAssessmentsViewModel
        {
            Tab = tab is "required" or "passed" or "failed" ? tab : "all",
            AllCount = cards.Count,
            RequiredCount = cards.Count(IsRequired),
            PassedCount = cards.Count(c => c.State == AssignmentState.Passed),
            FailedCount = cards.Count(IsFailed)
        };
        vm.Cards = vm.Tab switch
        {
            "required" => cards.Where(IsRequired).ToList(),
            "passed" => cards.Where(c => c.State == AssignmentState.Passed).ToList(),
            "failed" => cards.Where(IsFailed).ToList(),
            _ => cards
        };

        // Summary: each assignment's best RELEASED attempt.
        var best = progresses.Select(p => p.BestReleased).Where(b => b is not null).Select(b => b!).ToList();
        vm.CompletedCount = best.Count;
        vm.AverageScore = best.Count == 0 ? null : Math.Round(best.Average(b => b.ScorePercent), 1, MidpointRounding.AwayFromZero);

        if (best.Count > 0)
        {
            // Bank-category strengths from the snapshots, weighted by points.
            var ids = best.Select(b => b.Id).ToList();
            var categories = (await _context.AssessmentAttemptQuestions.AsNoTracking()
                    .Where(q => ids.Contains(q.AttemptId))
                    .GroupBy(q => new { q.CategoryNameSnapshot, q.CategoryNameEnSnapshot })
                    .Select(g => new { g.Key.CategoryNameSnapshot, g.Key.CategoryNameEnSnapshot, Points = g.Sum(q => q.Points), Awarded = g.Sum(q => q.AwardedPoints ?? 0) })
                    .ToListAsync(ct))
                .GroupBy(x => UiLanguage.Pick(x.CategoryNameSnapshot, x.CategoryNameEnSnapshot))
                .Select(g => new ResultCategoryRow { Name = g.Key, Points = g.Sum(x => x.Points), Awarded = g.Sum(x => x.Awarded) })
                .Where(c => c.Points > 0)
                .ToList();
            vm.StrongestCategory = categories.Where(c => c.Percent > 0).OrderByDescending(c => c.Percent).ThenByDescending(c => c.Points).FirstOrDefault();
            vm.WeakestCategory = categories.Count > 1 ? categories.OrderBy(c => c.Percent).ThenByDescending(c => c.Points).First() : null;
            if (vm.WeakestCategory is not null && vm.WeakestCategory.Percent >= 80) vm.WeakestCategory = null; // nothing to warn about
        }

        return vm;
    }

    public async Task<BranchAssessmentsCard> BuildHomeCardAsync(string userId, CancellationToken ct = default)
    {
        var today = AppClock.Today;
        var now = DateTime.UtcNow;
        var progresses = await AssessmentProgress.ForUserAsync(_context, userId, ct);
        var card = new BranchAssessmentsCard();

        // Current: running → open (late first, then soonest due) → waiting for grading / release.
        var current = progresses
            .Select(p => (P: p, S: p.State(today, now)))
            .Where(x => x.S is AssignmentState.InProgress or AssignmentState.NotStarted or AssignmentState.FailedCanRetry or AssignmentState.PendingRelease)
            .OrderBy(x => x.S switch { AssignmentState.InProgress => 0, AssignmentState.PendingRelease => 2, _ => 1 })
            .ThenBy(x => x.P.DueDate)
            .FirstOrDefault();
        if (current.P is not null)
        {
            var assigner = await _userManager.FindByIdAsync(current.P.AssignedByUserId);
            card.Current = new BranchAssessmentCurrent
            {
                AssignmentId = current.P.Id,
                ExamName = current.P.ExamName,
                AssignerName = assigner?.FullName ?? string.Empty,
                DueDate = current.P.DueDate,
                IsLate = current.P.IsLate(today),
                QuestionCount = current.P.QuestionCount,
                TimeLimitMinutes = current.P.TimeLimitMinutes,
                PassingPercent = current.P.PassingPercent,
                MaxAttempts = current.P.MaxAttempts,
                State = current.S,
                AwaitingGrading = current.S == AssignmentState.PendingRelease && current.P.LatestSubmitted?.IsAwaitingGrading == true
            };
        }

        card.Recent = progresses
            .Select(p => (P: p, A: p.Submitted.Where(a => a.IsReleased).OrderByDescending(a => a.SubmittedAt).FirstOrDefault()))
            .Where(x => x.A is not null)
            .OrderByDescending(x => x.A!.SubmittedAt)
            .Take(3)
            .Select(x => new BranchAssessmentRecent { AttemptId = x.A!.Id, ExamName = x.P.ExamName, ScorePercent = x.A.ScorePercent, Passed = x.A.Passed })
            .ToList();

        return card;
    }
}
