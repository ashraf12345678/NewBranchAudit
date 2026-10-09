using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02 (v2): snapshot of one question part (type, label, prompt, points, red line, numeric
/// answer/tolerance/unit, model answer, max chars) + the taker's answer (selected options on the
/// option rows, NumericValue, WrittenText) + the grade. The answer-key fields are never sent to the
/// taker's browser before release.
/// </summary>
public class AssessmentAttemptPart : BaseEntity
{
    public int AttemptQuestionId { get; set; }
    public AssessmentAttemptQuestion AttemptQuestion { get; set; } = null!;

    public int Order { get; set; }
    public string? Label { get; set; }
    public string? PromptSnapshot { get; set; }
    public string? PromptEnSnapshot { get; set; }
    public AssessmentPartType Type { get; set; } = AssessmentPartType.SingleChoice;
    public decimal Points { get; set; }
    public bool IsRedLine { get; set; }

    public decimal? NumericAnswer { get; set; }
    public decimal NumericTolerance { get; set; }
    public string? Unit { get; set; }
    public string? UnitEn { get; set; }

    public string? ModelAnswer { get; set; }
    public string? ModelAnswerEn { get; set; }
    public int MaxChars { get; set; } = 3000;
    public decimal? ChoicePoints { get; set; }

    // ---- the taker's answer ----
    public decimal? NumericValue { get; set; }
    public string? WrittenText { get; set; }

    // ---- grade ----
    /// <summary>Null until graded (manual parts: until every rubric item has its points).</summary>
    public decimal? AwardedPoints { get; set; }

    /// <summary>ChoiceWithJustification: the auto-graded choice half (0 or ChoicePoints).</summary>
    public decimal? ChoiceAwardedPoints { get; set; }

    /// <summary>Graded by the server (no human involved).</summary>
    public bool AutoGraded { get; set; }

    /// <summary>Red-line part not passed: set automatically for auto parts (not full points), by the grader's toggle for written ones.</summary>
    public bool RedLineFailed { get; set; }

    public ICollection<AssessmentAttemptOption> Options { get; set; } = new List<AssessmentAttemptOption>();
    public ICollection<AssessmentAttemptRubricItem> RubricItems { get; set; } = new List<AssessmentAttemptRubricItem>();
}
