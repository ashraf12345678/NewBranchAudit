namespace BranchAudit.Domain.Enums;

/// <summary>
/// 2026-10-02 (v2): the type of one PART of an exam question (a question = optional stem + 1..n
/// parts). Replaces v1's per-question AssessmentQuestionType. Stored as a string; SingleChoice first
/// (default) — keep it that way (CLAUDE.md rule 5).
/// </summary>
public enum AssessmentPartType
{
    /// <summary>≥ 2 options, exactly one correct. Auto-graded.</summary>
    SingleChoice = 0,

    /// <summary>The two fixed options «صح» / «خطأ», one correct. Auto-graded. Several TrueFalse parts
    /// under one question render as a compact statement list (TrueFalseSet).</summary>
    TrueFalse = 1,

    /// <summary>≥ 2 options, ≥ 1 correct — full points only when the selected set equals the correct set.</summary>
    MultipleChoice = 2,

    /// <summary>A number (answer ± absolute tolerance, optional unit). Auto-graded.</summary>
    Numeric = 3,

    /// <summary>Free text graded by the Quality Manager against rubric items.</summary>
    Written = 4,

    /// <summary>Options (auto-graded, ChoicePoints) + a written justification graded by rubric.</summary>
    ChoiceWithJustification = 5
}
