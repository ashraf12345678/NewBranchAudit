using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02: "draw Count random active questions from Category". v2: belongs to a SECTION and only
/// draws questions worth exactly QuestionPoints, so every draw has the same maximum (the spec's "all
/// candidates of a rule have the same points" — stored on the rule so a later bank edit can't change
/// the max; an addition to the spec's field list).
/// </summary>
public class AssessmentCategoryRule : BaseEntity
{
    public int AssessmentId { get; set; }
    public Assessment Assessment { get; set; } = null!;

    public int SectionId { get; set; }
    public AssessmentSection Section { get; set; } = null!;

    public int CategoryId { get; set; }
    public AssessmentCategory Category { get; set; } = null!;

    public int Count { get; set; }

    public decimal QuestionPoints { get; set; }
}
