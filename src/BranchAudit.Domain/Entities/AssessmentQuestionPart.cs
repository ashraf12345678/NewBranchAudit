using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02 (v2): one gradable part of a bank question. Type-specific fields are used only by their
/// type (the editor clears the others). Replaced as a set when the question is edited — attempts keep
/// their own snapshot copies (AssessmentAttemptPart), so nothing references these rows by FK.
/// </summary>
public class AssessmentQuestionPart : BaseEntity
{
    public int QuestionId { get; set; }
    public AssessmentQuestion Question { get; set; } = null!;

    public int Order { get; set; }

    /// <summary>«أ», «ب», … — set automatically when the question has more than one part, else null.</summary>
    public string? Label { get; set; }

    /// <summary>The part's own question / statement / requirements list (may be empty for a single-part question).</summary>
    public string? Prompt { get; set; }
    public string? PromptEn { get; set; }

    public AssessmentPartType Type { get; set; } = AssessmentPartType.SingleChoice;

    /// <summary>&gt; 0, step 0.5. ChoiceWithJustification: ChoicePoints + rubric total.</summary>
    public decimal Points { get; set; }

    /// <summary>«خط أحمر»: not getting full points here fails the exam (and its section) whatever the score.</summary>
    public bool IsRedLine { get; set; }

    // ---- Numeric ----
    public decimal? NumericAnswer { get; set; }

    /// <summary>Absolute: |value − answer| ≤ tolerance gets full points.</summary>
    public decimal NumericTolerance { get; set; }
    public string? Unit { get; set; }
    public string? UnitEn { get; set; }

    // ---- Written / justification (graders only — never sent to the taker) ----
    public string? ModelAnswer { get; set; }
    public string? ModelAnswerEn { get; set; }
    public int MaxChars { get; set; } = 3000;

    // ---- ChoiceWithJustification ----
    /// <summary>Points of the auto-graded choice half; the justification is worth the rubric total.</summary>
    public decimal? ChoicePoints { get; set; }

    public ICollection<AssessmentOption> Options { get; set; } = new List<AssessmentOption>();
    public ICollection<AssessmentRubricItem> RubricItems { get; set; } = new List<AssessmentRubricItem>();
}
