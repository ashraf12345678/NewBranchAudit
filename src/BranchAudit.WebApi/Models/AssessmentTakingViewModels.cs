using BranchAudit.Application.Assessments;
using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

// 2026-10-02: Employee Assessments — taking an exam (also the builder's / editor's «معاينة»), the
// result page, «تقييماتي» and the BranchHome card. v2: part-based questions, sections, bands.
// SECURITY: nothing in the Exam* shapes carries IsCorrect, numeric answers/tolerance, rubric items,
// model answers, grader comments or awarded points. The exam page is rendered only from them, so
// the answer key can't reach the browser before the result is released.

public class ExamViewModel
{
    /// <summary>The builder's / editor's preview: a sample draw, nothing saved, no save/submit endpoints.</summary>
    public bool IsPreview { get; set; }

    public int AttemptId { get; set; }
    public int AssignmentId { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public string TakerName { get; set; } = string.Empty;
    public string? BranchName { get; set; }
    public int AttemptNumber { get; set; } = 1;
    public int MaxAttempts { get; set; } = 1;
    public decimal MaxPoints { get; set; }
    public int PassingPercent { get; set; }

    /// <summary>Seconds left on the server's deadline (null = untimed).</summary>
    public int? RemainingSeconds { get; set; }
    public int CurrentIndex { get; set; }

    public List<ExamSectionView> Sections { get; set; } = new();
    public List<ExamQuestionView> Questions { get; set; } = new();
}

public class ExamSectionView
{
    public int Index { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class ExamQuestionView
{
    /// <summary>AssessmentAttemptQuestion.Id (index in preview).</summary>
    public int Id { get; set; }
    public int SectionIndex { get; set; }
    public string SectionName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string Stem { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public AssessmentQuestionKind Kind { get; set; }
    public decimal Points { get; set; }
    public bool HasRedLine => Parts.Any(p => p.IsRedLine);
    public bool IsFlagged { get; set; }
    public List<ExamPartView> Parts { get; set; } = new();
    public bool IsAnswered => Parts.Count > 0 && Parts.All(p => p.IsAnswered);
    public bool IsPartlyAnswered => Parts.Any(p => p.IsAnswered);
}

public class ExamPartView
{
    /// <summary>AssessmentAttemptPart.Id (index in preview).</summary>
    public int Id { get; set; }
    public string? Label { get; set; }
    public string? Prompt { get; set; }
    public AssessmentPartType Type { get; set; }
    public decimal Points { get; set; }
    public bool IsRedLine { get; set; }
    public string? Unit { get; set; }
    public int MaxChars { get; set; } = 3000;
    public List<ExamOptionView> Options { get; set; } = new();

    /// <summary>The saved number as typed back to the input ("180", "2.5").</summary>
    public string? NumericText { get; set; }
    public string? WrittenText { get; set; }

    public bool IsAnswered => Type switch
    {
        AssessmentPartType.Numeric => !string.IsNullOrEmpty(NumericText),
        AssessmentPartType.Written => !string.IsNullOrWhiteSpace(WrittenText),
        AssessmentPartType.ChoiceWithJustification => Options.Any(o => o.IsSelected) || !string.IsNullOrWhiteSpace(WrittenText),
        _ => Options.Any(o => o.IsSelected)
    };
}

public class ExamOptionView
{
    /// <summary>AssessmentAttemptOption.Id (index in preview).</summary>
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsSelected { get; set; }
}

/// <summary>The instructions screen shown before an attempt starts (or why it can't start).</summary>
public class ExamStartViewModel
{
    public int AssignmentId { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public string? Instructions { get; set; }
    public string AssignerName { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public bool IsOverdue { get; set; }
    public int QuestionCount { get; set; }
    public decimal MaxPoints { get; set; }
    public int SectionCount { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public int PassingPercent { get; set; }
    public int MaxAttempts { get; set; }
    public int AttemptsUsed { get; set; }
    public bool ShowAnswersAfterSubmit { get; set; }
    public bool HasRedLines { get; set; }

    /// <summary>Null = can start now; otherwise the reason (already localized).</summary>
    public string? BlockedReason { get; set; }

    /// <summary>The latest submitted attempt (to link its result), if any.</summary>
    public int? LastAttemptId { get; set; }
}

/// <summary>JSON body of MyAssessments/SaveAnswer (AJAX, anti-forgery header). One part per request
/// (PartId), and/or the question's flag and the current index.</summary>
public class ExamSaveRequest
{
    public int QuestionId { get; set; }
    public int? PartId { get; set; }
    public List<int>? OptionIds { get; set; }

    /// <summary>As typed (Arabic-Indic digits and "," allowed — normalized on the server). Empty = clear.</summary>
    public string? Numeric { get; set; }
    public string? Written { get; set; }
    public bool? Flagged { get; set; }
    public int? CurrentIndex { get; set; }
}

// ---------------------------------------------------------------- result (v2 mockup 7)

public class ExamResultViewModel
{
    public int AttemptId { get; set; }
    public int AssignmentId { get; set; }
    public int AssessmentId { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public string TakerName { get; set; } = string.Empty;
    public string TakerFirstName { get; set; } = string.Empty;
    public string? BranchName { get; set; }
    public string? GraderName { get; set; }

    /// <summary>Business-local submit time.</summary>
    public DateTime SubmittedAtLocal { get; set; }
    public AssessmentAttemptStatus Status { get; set; }

    /// <summary>False while waiting for grading / release — the taker then sees no score at all.</summary>
    public bool IsReleased { get; set; }
    public bool IsAwaitingGrading => Status == AssessmentAttemptStatus.AwaitingGrading;

    public decimal TotalPoints { get; set; }
    public decimal MaxPoints { get; set; }
    public decimal ScorePercent { get; set; }
    public bool Passed { get; set; }
    public int PassingPercent { get; set; }
    public bool RedLineFailed { get; set; }
    public int CorrectCount { get; set; }
    public int TotalCount { get; set; }
    public string Duration { get; set; } = string.Empty;
    public int AttemptNumber { get; set; }
    public int MaxAttempts { get; set; }
    public bool AutoSubmitted { get; set; }

    public string? BandLabel { get; set; }
    public AssessmentBandTone BandTone { get; set; }
    public bool BandRequiresRetake { get; set; }
    public List<ResultBandCard> Bands { get; set; } = new();

    public List<ResultSectionRow> Sections { get; set; } = new();
    public List<ResultRedLineItem> RedLines { get; set; } = new();
    public int? TrainingTaskId { get; set; }
    public string? GraderComment { get; set; }

    /// <summary>ShowAnswersAfterSubmit (always true for the QM's review).</summary>
    public bool ShowReview { get; set; }
    public List<ResultReviewItem> Review { get; set; } = new();
    public int WrongCount => Review.Count(r => !r.IsFull);

    // taker actions
    public bool CanRetry { get; set; }
    public string? RetryBlockedReason { get; set; }
    public bool HasAttemptsLeft { get; set; }

    /// <summary>The Quality Manager's read-only review (AssessmentResults/Attempt).</summary>
    public bool IsManagerView { get; set; }
}

public class ResultBandCard
{
    public int MinPercent { get; set; }
    public int MaxPercent { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? Description { get; set; }
    public AssessmentBandTone Tone { get; set; }
    public bool IsMine { get; set; }
}

public class ResultSectionRow
{
    public string Name { get; set; } = string.Empty;
    public decimal Score { get; set; }
    public decimal MaxPoints { get; set; }
    public decimal Percent { get; set; }
    public int? PassPercent { get; set; }
    public bool MetMinimum { get; set; } = true;
    public bool RedLineFailed { get; set; }
}

public class ResultRedLineItem
{
    public string Reference { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public string? Label { get; set; }

    /// <summary>Only when the exam shows answers after submit (else null).</summary>
    public string? YourAnswer { get; set; }
    public string? CorrectAnswer { get; set; }
}

public class ResultReviewItem
{
    public string Reference { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public string Stem { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public decimal Points { get; set; }
    public decimal Awarded { get; set; }
    public bool IsFull => Awarded >= Points;
    public string? Explanation { get; set; }
    public List<ResultReviewPart> Parts { get; set; } = new();
}

public class ResultReviewPart
{
    public string? Label { get; set; }
    public string? Prompt { get; set; }
    public AssessmentPartType Type { get; set; }
    public decimal Points { get; set; }
    public decimal Awarded { get; set; }
    public bool IsFull => Awarded >= Points;
    public bool IsRedLine { get; set; }
    public bool RedLineFailed { get; set; }
    public bool Answered { get; set; }

    /// <summary>Auto parts: what was chosen / typed, and the right answer.</summary>
    public string? YourAnswer { get; set; }
    public string? CorrectAnswer { get; set; }

    /// <summary>Written / justification: the text, the rubric points and the model answer.</summary>
    public string? WrittenText { get; set; }
    public decimal? ChoiceAwarded { get; set; }
    public decimal? ChoicePoints { get; set; }
    public string? ModelAnswer { get; set; }
    public List<ResultRubricRow> Rubric { get; set; } = new();
}

public class ResultRubricRow
{
    public string Text { get; set; } = string.Empty;
    public decimal Points { get; set; }
    public decimal Awarded { get; set; }
    public string? ModelAnswer { get; set; }
}

public class ResultCategoryRow
{
    public string Name { get; set; } = string.Empty;
    public decimal Awarded { get; set; }
    public decimal Points { get; set; }
    public int Percent => Points == 0 ? 0 : (int)Math.Round(100m * Awarded / Points, MidpointRounding.AwayFromZero);
}

// ---------------------------------------------------------------- «تقييماتي» history (mockup 8)

public class MyAssessmentsViewModel
{
    /// <summary>all | required | passed | failed</summary>
    public string Tab { get; set; } = "all";
    public List<MyAssessmentCard> Cards { get; set; } = new();
    public int AllCount { get; set; }
    public int RequiredCount { get; set; }
    public int PassedCount { get; set; }
    public int FailedCount { get; set; }

    // summary card
    public decimal? AverageScore { get; set; }
    public int CompletedCount { get; set; }
    public ResultCategoryRow? StrongestCategory { get; set; }
    public ResultCategoryRow? WeakestCategory { get; set; }
}

public class MyAssessmentCard
{
    public int AssignmentId { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public BranchAudit.WebApi.Services.AssignmentState State { get; set; }
    public bool AwaitingGrading { get; set; }
    public bool IsLate { get; set; }
    public DateOnly DueDate { get; set; }
    public DateOnly AvailableFrom { get; set; }
    public int QuestionCount { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public int AttemptsUsed { get; set; }
    public int MaxAttempts { get; set; }

    /// <summary>Best released score (passed/failed cards).</summary>
    public decimal? Score { get; set; }
    public string? BandLabel { get; set; }
    public AssessmentBandTone BandTone { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public int? ResultAttemptId { get; set; }
}

// ---------------------------------------------------------------- BranchHome «تقييماتي» card (mockup 5)

public class BranchAssessmentsCard
{
    public BranchAssessmentCurrent? Current { get; set; }
    public List<BranchAssessmentRecent> Recent { get; set; } = new();

    /// <summary>The hero tile «آخر امتحان»: latest released result.</summary>
    public BranchAssessmentRecent? Last => Recent.FirstOrDefault();
}

public class BranchAssessmentCurrent
{
    public int AssignmentId { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public string AssignerName { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public bool IsLate { get; set; }
    public int QuestionCount { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public int PassingPercent { get; set; }
    public int MaxAttempts { get; set; }
    public BranchAudit.WebApi.Services.AssignmentState State { get; set; }
    public bool AwaitingGrading { get; set; }
}

public class BranchAssessmentRecent
{
    public int AttemptId { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public decimal ScorePercent { get; set; }
    public bool Passed { get; set; }
}
