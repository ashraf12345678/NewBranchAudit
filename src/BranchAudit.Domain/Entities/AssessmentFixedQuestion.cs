using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>2026-10-02: a bank question picked for an exam, in display Order. v2: it belongs to a SECTION
/// (AssessmentId stays for the unique "a question once per exam" index).</summary>
public class AssessmentFixedQuestion : BaseEntity
{
    public int AssessmentId { get; set; }
    public Assessment Assessment { get; set; } = null!;

    public int SectionId { get; set; }
    public AssessmentSection Section { get; set; } = null!;

    public int QuestionId { get; set; }
    public AssessmentQuestion Question { get; set; } = null!;

    public int Order { get; set; }
}
