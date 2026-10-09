using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02 (v2): one grading criterion of a Written part (or of a ChoiceWithJustification part's
/// justification). The items' points must add up to the written points. Graders only — never sent
/// to the taker. ModelAnswer (optional) is the per-criterion model answer shown on the grading screen
/// (mockup 6) — an addition to the spec's Text + Points.
/// </summary>
public class AssessmentRubricItem : BaseEntity
{
    public int PartId { get; set; }
    public AssessmentQuestionPart Part { get; set; } = null!;

    public int Order { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? TextEn { get; set; }

    /// <summary>Step 0.5.</summary>
    public decimal Points { get; set; }

    public string? ModelAnswer { get; set; }
    public string? ModelAnswerEn { get; set; }
}
