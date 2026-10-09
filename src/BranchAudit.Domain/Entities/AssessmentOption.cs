using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02: an answer option. v2: belongs to a PART (SingleChoice / TrueFalse / MultipleChoice /
/// ChoiceWithJustification), not to the question. IsCorrect is server-side truth: it is never sent to
/// the browser of someone taking an exam (the attempt's own snapshot copy is graded on the server).
/// </summary>
public class AssessmentOption : BaseEntity
{
    public int PartId { get; set; }
    public AssessmentQuestionPart Part { get; set; } = null!;

    public string Text { get; set; } = string.Empty;
    public string? TextEn { get; set; }

    public bool IsCorrect { get; set; }

    public int Order { get; set; }
}
