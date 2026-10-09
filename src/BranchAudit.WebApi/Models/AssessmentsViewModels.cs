using System.Text.Json;
using System.Text.Json.Serialization;
using BranchAudit.Application.Assessments;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Models;

// 2026-10-02: Employee Assessments (التقييمات) — Quality Manager screens: question bank + editor, exams
// list, exam builder, assign modal, results, manual grading. Taking an exam / results for the taker:
// AssessmentTakingViewModels.cs. v2 (same day): part-based questions, sections, bands, grading.

public static class AssessmentLabels
{
    /// <summary>JSON for the editor/builder scripts (camelCase, enums as names).</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Kind(AssessmentQuestionKind kind) => kind switch
    {
        AssessmentQuestionKind.TrueFalse => UiText.T("صح / خطأ"),
        AssessmentQuestionKind.TrueFalseSet => UiText.T("صح أو خطأ · كذا عبارة"),
        AssessmentQuestionKind.MultipleChoice => UiText.T("أكثر من إجابة"),
        AssessmentQuestionKind.Numeric => UiText.T("مسألة حسابية"),
        AssessmentQuestionKind.Written => UiText.T("إجابة مكتوبة"),
        AssessmentQuestionKind.ChoiceWithJustification => UiText.T("اختيار + تبرير"),
        AssessmentQuestionKind.Composite => UiText.T("سؤال مركّب"),
        _ => UiText.T("اختيار من متعدد")
    };

    /// <summary>site.css --rgb-* token for the kind badge.</summary>
    public static string KindVar(AssessmentQuestionKind kind) => kind switch
    {
        AssessmentQuestionKind.TrueFalse or AssessmentQuestionKind.TrueFalseSet => "--rgb-success",
        AssessmentQuestionKind.MultipleChoice or AssessmentQuestionKind.Written => "--rgb-violet",
        AssessmentQuestionKind.Numeric => "--rgb-info",
        AssessmentQuestionKind.Composite or AssessmentQuestionKind.ChoiceWithJustification => "--rgb-warning",
        _ => "--rgb-info"
    };

    public static string PartType(AssessmentPartType type) => type switch
    {
        AssessmentPartType.TrueFalse => UiText.T("صح / خطأ"),
        AssessmentPartType.MultipleChoice => UiText.T("أكثر من إجابة"),
        AssessmentPartType.Numeric => UiText.T("رقمي"),
        AssessmentPartType.Written => UiText.T("مكتوب"),
        AssessmentPartType.ChoiceWithJustification => UiText.T("اختيار + تبرير"),
        _ => UiText.T("اختيار من متعدد")
    };

    public static string Skill(AssessmentSkillType skill) => skill switch
    {
        AssessmentSkillType.Calculation => UiText.T("حسابي"),
        AssessmentSkillType.FieldScenario => UiText.T("موقف ميداني"),
        _ => UiText.T("مفاهيم")
    };

    public static string ToneVar(AssessmentBandTone tone) => tone switch
    {
        AssessmentBandTone.Info => "--rgb-info",
        AssessmentBandTone.Warning => "--rgb-warning",
        AssessmentBandTone.Danger => "--rgb-danger",
        _ => "--rgb-success"
    };

    public static string Tone(AssessmentBandTone tone) => tone switch
    {
        AssessmentBandTone.Info => UiText.T("أزرق"),
        AssessmentBandTone.Warning => UiText.T("برتقالي"),
        AssessmentBandTone.Danger => UiText.T("أحمر"),
        _ => UiText.T("أخضر")
    };

    public static string Status(AssessmentStatus status) => status switch
    {
        AssessmentStatus.Published => UiText.T("منشور"),
        AssessmentStatus.Archived => UiText.T("مؤرشف"),
        _ => UiText.T("مسودة")
    };

    public static string StatusVar(AssessmentStatus status) => status switch
    {
        AssessmentStatus.Published => "--rgb-success",
        AssessmentStatus.Archived => "--rgb-text-faint",
        _ => "--rgb-warning"
    };

    public static string Recurrence(AssessmentRecurrence r) => r switch
    {
        AssessmentRecurrence.Monthly => UiText.T("كل شهر"),
        AssessmentRecurrence.Quarterly => UiText.T("كل 3 شهور"),
        AssessmentRecurrence.SemiAnnual => UiText.T("كل 6 شهور"),
        AssessmentRecurrence.Annual => UiText.T("كل سنة"),
        _ => UiText.T("مرة واحدة")
    };

    /// <summary>Arabic option/part letters أ ب ج د … (English: A B C D …).</summary>
    public static string Letter(int index)
    {
        const string ar = "أبجدهوزحطي";
        if (UiLanguage.IsEnglish) return ((char)('A' + Math.Min(index, 25))).ToString();
        return index < ar.Length ? ar[index].ToString() : (index + 1).ToString();
    }

    /// <summary>Stored part label (always Arabic, like other stored text): أ ب ج …</summary>
    public static string StoredLetter(int index)
    {
        const string ar = "أبجدهوزحطي";
        return index < ar.Length ? ar[index].ToString() : (index + 1).ToString();
    }

    /// <summary>Points for display: 4, 4.5 (never "4.0").</summary>
    public static string Points(decimal value) =>
        value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>«N درجات» / «درجة واحدة» / «درجتين».</summary>
    public static string PointsText(decimal value) => value switch
    {
        1m => UiText.T("درجة واحدة"),
        2m => UiText.T("درجتين"),
        _ => UiText.T("{0} درجات", Points(value))
    };
}

// ---------------------------------------------------------------- question bank

public class AssessmentBankViewModel
{
    public List<AssessmentCategoryRow> Categories { get; set; } = new();
    public int TotalActiveQuestions { get; set; }
    public int ActiveCategoryCount => Categories.Count(c => c.IsActive);

    // filters (GET)
    public int? CategoryId { get; set; }

    /// <summary>all | choice | tf | numeric | written | composite | image</summary>
    public string Type { get; set; } = "all";
    public string? Search { get; set; }
    public bool ShowInactive { get; set; }

    public List<AssessmentQuestionRow> Questions { get; set; } = new();

    /// <summary>Distinct audit category names, for the category «مرتبط بتصنيف تدقيق» field.</summary>
    public List<string> AuditCategoryNames { get; set; } = new();
}

public class AssessmentCategoryRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string? RelatedAuditCategoryName { get; set; }
    public bool IsActive { get; set; }
    public int ActiveQuestionCount { get; set; }
    public string DisplayName => UiLanguage.Pick(Name, NameEn);
}

public class AssessmentQuestionRow
{
    public int Id { get; set; }
    public string Reference => BranchAudit.Domain.Entities.AssessmentQuestion.FormatReference(Id);
    public string Text { get; set; } = string.Empty;
    public AssessmentQuestionKind Kind { get; set; }
    public int PartCount { get; set; }
    public decimal Points { get; set; }
    public bool HasRedLine { get; set; }
    public AssessmentSkillType SkillType { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public bool HasImage { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Auto parts: % of answered snapshot copies that got full points; manual parts: average %
    /// of points. Null = never answered.</summary>
    public decimal? CorrectRate { get; set; }

    /// <summary>Exams (not archived) that use it: picked as a fixed question, or drawing from its category at its points.</summary>
    public int ExamCount { get; set; }
}

// ---------------------------------------------------------------- question editor (v2, mockup 8)

public class AssessmentQuestionEditorViewModel
{
    public int? Id { get; set; }
    public string Reference => Id is int id ? BranchAudit.Domain.Entities.AssessmentQuestion.FormatReference(id) : string.Empty;
    public int CategoryId { get; set; }
    public AssessmentSkillType SkillType { get; set; } = AssessmentSkillType.Concept;
    public string? Stem { get; set; }
    public string? StemEn { get; set; }
    public string? Explanation { get; set; }
    public string? ExplanationEn { get; set; }
    public string? ImagePath { get; set; }
    public bool RemoveImage { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The parts as JSON (built by wwwroot/js/assessment-editor.js on submit).</summary>
    public string? PartsJson { get; set; }

    // display only
    public List<AssessmentPartInput> Parts { get; set; } = new();
    public List<AssessmentCategoryRow> Categories { get; set; } = new();
    public int AttemptCount { get; set; }
    public string? ReturnUrl { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>One part as the editor posts it (JSON).</summary>
public class AssessmentPartInput
{
    public AssessmentPartType Type { get; set; } = AssessmentPartType.SingleChoice;
    public string? Prompt { get; set; }
    public string? PromptEn { get; set; }
    public decimal Points { get; set; } = 1;
    public bool IsRedLine { get; set; }
    public decimal? NumericAnswer { get; set; }
    public decimal NumericTolerance { get; set; }
    public string? Unit { get; set; }
    public string? UnitEn { get; set; }
    public string? ModelAnswer { get; set; }
    public string? ModelAnswerEn { get; set; }
    public int MaxChars { get; set; } = 3000;
    public decimal? ChoicePoints { get; set; }
    public List<AssessmentOptionInput> Options { get; set; } = new();
    public List<AssessmentRubricInput> Rubric { get; set; } = new();
}

public class AssessmentOptionInput
{
    public string? Text { get; set; }
    public string? TextEn { get; set; }
    public bool IsCorrect { get; set; }
}

public class AssessmentRubricInput
{
    public string? Text { get; set; }
    public string? TextEn { get; set; }
    public decimal Points { get; set; }
    public string? ModelAnswer { get; set; }
    public string? ModelAnswerEn { get; set; }
}

// ---------------------------------------------------------------- exams list

public class AssessmentsIndexViewModel
{
    public List<AssessmentListRow> Rows { get; set; } = new();
    public bool ShowArchived { get; set; }
    public int ArchivedCount { get; set; }
}

public class AssessmentListRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public AssessmentStatus Status { get; set; }
    public int SectionCount { get; set; }
    public int QuestionCount { get; set; }
    public decimal MaxPoints { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public int PassingPercent { get; set; }

    /// <summary>Not-cancelled assignments.</summary>
    public int AssignmentCount { get; set; }

    /// <summary>Assignments with at least one submitted attempt.</summary>
    public int CompletedCount { get; set; }
    public int CompletionPercent => AssignmentCount == 0 ? 0 : (int)Math.Round(100.0 * CompletedCount / AssignmentCount);

    /// <summary>Average of each completed assignment's best graded score.</summary>
    public decimal? AverageScore { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ---------------------------------------------------------------- builder (v2: sections + bands)

public class AssessmentBuilderViewModel
{
    public int? Id { get; set; }
    public string? Name { get; set; }
    public string? NameEn { get; set; }
    public string? Instructions { get; set; }

    public int PassingPercent { get; set; } = 85;
    public int? TimeLimitMinutes { get; set; } = 60;
    public int MaxAttempts { get; set; } = 1;
    public int CooldownHours { get; set; }

    public bool ShowAnswersAfterSubmit { get; set; } = true;
    public bool ShuffleQuestionsAndOptions { get; set; }
    public bool ShowResultImmediately { get; set; } = true;

    /// <summary>Sections + bands as JSON (built by the builder script on submit).</summary>
    public string? StructureJson { get; set; }

    // display
    public List<AssessmentSectionInput> Sections { get; set; } = new();
    public List<AssessmentBandInput> Bands { get; set; } = new();

    public AssessmentStatus Status { get; set; } = AssessmentStatus.Draft;

    /// <summary>Attempts exist → sections, picks, rules, bands and pass mark are read-only (results must stay comparable).</summary>
    public bool IsLocked { get; set; }
    public int AttemptCount { get; set; }

    // options for the pickers (no answers — only what the picker shows)
    public List<BankQuestionOption> BankQuestions { get; set; } = new();
    public List<BankCategoryOption> BankCategories { get; set; } = new();

    /// <summary>«اقتراح: N فروع بتقع في …» (section 6), or null.</summary>
    public string? SuggestionText { get; set; }

    /// <summary>Open the assign modal on load (after «حفظ وإسناد»).</summary>
    public bool OpenAssign { get; set; }
    public AssessmentAssignViewModel? Assign { get; set; }

    public List<string> ErrorMessages { get; set; } = new();
}

/// <summary>Builder JSON: { sections: [...], bands: [...] }.</summary>
public class AssessmentStructureInput
{
    public List<AssessmentSectionInput> Sections { get; set; } = new();
    public List<AssessmentBandInput> Bands { get; set; } = new();
}

public class AssessmentSectionInput
{
    public string? Name { get; set; }
    public string? NameEn { get; set; }
    public int? PassPercent { get; set; }
    public List<int> FixedQuestionIds { get; set; } = new();
    public List<AssessmentRuleInput> Rules { get; set; } = new();
}

public class AssessmentRuleInput
{
    public int CategoryId { get; set; }
    public int Count { get; set; }
    public decimal QuestionPoints { get; set; }
}

public class AssessmentBandInput
{
    public int MinPercent { get; set; }
    public int MaxPercent { get; set; }
    public string? Label { get; set; }
    public string? LabelEn { get; set; }
    public string? Description { get; set; }
    public string? DescriptionEn { get; set; }
    public AssessmentBandTone Tone { get; set; }
    public bool RequiresRetake { get; set; }
}

public class BankQuestionOption
{
    public int Id { get; set; }
    public string Reference => BranchAudit.Domain.Entities.AssessmentQuestion.FormatReference(Id);
    public string Text { get; set; } = string.Empty;
    public AssessmentQuestionKind Kind { get; set; }
    public AssessmentSkillType SkillType { get; set; }
    public decimal Points { get; set; }
    public bool HasRedLine { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public bool HasImage { get; set; }

    /// <summary>False for a deactivated question still picked by this exam (it is skipped when drawing).</summary>
    public bool IsActive { get; set; } = true;
}

public class BankCategoryOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    /// <summary>Usable questions per points value (a random rule draws ONE points value).</summary>
    public Dictionary<string, int> AvailableByPoints { get; set; } = new();

    /// <summary>Skill type of the category's questions per points value (composition hint for random rules).</summary>
    public Dictionary<string, AssessmentSkillType> SkillByPoints { get; set; } = new();
}

// ---------------------------------------------------------------- assign modal

public class AssessmentAssignViewModel
{
    public int AssessmentId { get; set; }
    public string AssessmentName { get; set; } = string.Empty;
    public int QuestionCount { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public bool IsPublished { get; set; }

    public List<AssignableManagerOption> Managers { get; set; } = new();
    public DateOnly DefaultDueDate { get; set; }

    /// <summary>«مقترحين لأنهم بيقعوا في «X» في الزيارات», or null.</summary>
    public string? SuggestionHint { get; set; }

    /// <summary>Where to come back after assigning (local only).</summary>
    public string ReturnUrl { get; set; } = string.Empty;
}

public class AssignableManagerOption
{
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public bool IsSuggested { get; set; }

    /// <summary>Already has an open assignment of this exam (would be skipped).</summary>
    public bool HasOpenAssignment { get; set; }
}

// ---------------------------------------------------------------- results (mockup 4 + v2)

public class AssessmentResultsViewModel
{
    public List<AssessmentPickOption> Exams { get; set; } = new();
    public int? AssessmentId { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public DateOnly? LastDueDate { get; set; }
    public int PassingPercent { get; set; }
    public decimal MaxPoints { get; set; }
    public bool ShowResultImmediately { get; set; } = true;

    // filters
    /// <summary>all | passed | failed | incomplete | grading</summary>
    public string Status { get; set; } = "all";
    public int? BranchId { get; set; }
    public List<AssessmentPickOption> Branches { get; set; } = new();

    // KPIs (whole exam, before the status/branch filters)
    public int Assigned { get; set; }
    public int Completed { get; set; }
    public int CompletedPercent => Assigned == 0 ? 0 : (int)Math.Round(100.0 * Completed / Assigned);
    public int Passed { get; set; }
    public int NotFinished { get; set; }
    public int LateCount { get; set; }
    public decimal? AverageScore { get; set; }
    public int AwaitingGradingCount { get; set; }

    // tab counts (after the branch filter)
    public int AllCount { get; set; }
    public int PassedCount { get; set; }
    public int FailedCount { get; set; }
    public int IncompleteCount { get; set; }
    public int GradingCount { get; set; }

    public List<AssessmentResultRow> Rows { get; set; } = new();

    /// <summary>Graded, not released attempts (exam waits for «اعتماد النتائج»).</summary>
    public int PendingReleaseCount { get; set; }

    /// <summary>All attempts awaiting manual grading, any exam (the queue chip).</summary>
    public int GradingQueueCount { get; set; }

    public List<HardPartRow> HardestParts { get; set; } = new();
    public List<SectionAverageRow> SectionAverages { get; set; } = new();
    public List<AssessmentResultHint> Hints { get; set; } = new();

    /// <summary>Department managers (TasksController.Create's rule) — the hint's «ابعتله مهمة تدريب» opens the task modal.</summary>
    public bool CanCreateTasks { get; set; }
}

public class AssessmentPickOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class AssessmentResultRow
{
    public int AssignmentId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Initials { get; set; } = string.Empty;
    public int? BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public BranchAudit.WebApi.Services.AssignmentState State { get; set; }
    public bool IsLate { get; set; }
    public string StatusLabel { get; set; } = string.Empty;
    public string StatusVar { get; set; } = "--rgb-info";
    public decimal? BestScore { get; set; }
    public bool BestPassed { get; set; }
    public string? BandLabel { get; set; }
    public AssessmentBandTone BandTone { get; set; }
    public bool RedLineFailed { get; set; }
    public int AttemptsUsed { get; set; }
    public int MaxAttempts { get; set; }
    public DateOnly DueDate { get; set; }
    public DateTime? SubmittedAtLocal { get; set; }
    public int? ReviewAttemptId { get; set; }

    /// <summary>An attempt of this assignment waits for manual grading («صحّح»).</summary>
    public int? GradeAttemptId { get; set; }
    public bool CanRemind { get; set; }
    public DateTime? ReminderSentAt { get; set; }
    public bool CanCancel { get; set; }

    /// <summary>outcome bucket for the tabs: passed | failed | incomplete | grading</summary>
    public string Bucket { get; set; } = "incomplete";
}

/// <summary>«أصعب الأسئلة» per PART: auto parts = full-points rate, manual parts = average % of points.</summary>
public class HardPartRow
{
    public string Reference { get; set; } = string.Empty;
    public string? Label { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public int Answers { get; set; }
    public int Rate { get; set; }
}

public class SectionAverageRow
{
    public string Name { get; set; } = string.Empty;
    public decimal AveragePercent { get; set; }
    public int Attempts { get; set; }
}

/// <summary>«رسب مرتين، وفرعه بيقع في …» (section 6).</summary>
public class AssessmentResultHint
{
    public string UserName { get; set; } = string.Empty;
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public int FailedAttempts { get; set; }
    public string AuditCategory { get; set; } = string.Empty;
    public int AuditsWithFailures { get; set; }
    public int AuditsConsidered { get; set; }
}

// ---------------------------------------------------------------- manual grading (mockup 6)

public class GradingQueueViewModel
{
    public List<GradingQueueRow> Rows { get; set; } = new();
}

public class GradingQueueRow
{
    public int AttemptId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? BranchName { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public DateTime SubmittedAtLocal { get; set; }
    public int PartsToGrade { get; set; }
    public int PartsGraded { get; set; }
}

public class GradingViewModel
{
    public int AttemptId { get; set; }
    public int AssessmentId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? BranchName { get; set; }
    public string ExamName { get; set; } = string.Empty;
    public AssessmentAttemptStatus Status { get; set; }
    public bool ShowResultImmediately { get; set; }

    /// <summary>Points the server graded on submit / their maximum.</summary>
    public decimal AutoPoints { get; set; }
    public decimal AutoMax { get; set; }

    /// <summary>Auto points + manual points given so far.</summary>
    public decimal RunningTotal { get; set; }
    public decimal MaxPoints { get; set; }
    public int Remaining { get; set; }

    public List<GradingPartItem> Parts { get; set; } = new();
    public GradingPartItem? Current { get; set; }
    public int CurrentIndex { get; set; }
    public string? GraderComment { get; set; }
    public int GradingQueueCount { get; set; }
    public bool AllGraded => Remaining == 0;
    public bool IsReadOnly => Status is AssessmentAttemptStatus.Released;
}

public class GradingPartItem
{
    public int PartId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public int QuestionNumber { get; set; }
    public string? Label { get; set; }
    public string ShortTitle { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public AssessmentPartType Type { get; set; }
    public decimal Points { get; set; }
    public decimal? AwardedPoints { get; set; }
    public bool IsGraded => AwardedPoints.HasValue;
    public bool IsRedLine { get; set; }
    public bool RedLineFailed { get; set; }

    // detail (current part only)
    public string Stem { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public string? Prompt { get; set; }
    public string? WrittenText { get; set; }
    public string? ModelAnswer { get; set; }
    public decimal? ChoicePoints { get; set; }
    public decimal? ChoiceAwardedPoints { get; set; }
    public string? ChosenOption { get; set; }
    public string? CorrectOption { get; set; }
    public List<GradingRubricItem> Rubric { get; set; } = new();
}

public class GradingRubricItem
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? ModelAnswer { get; set; }
    public decimal Points { get; set; }
    public decimal? AwardedPoints { get; set; }
}
