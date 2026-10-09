using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02 (v2): a section of an exam («القسم 1: المبيعات وهندسة المنيو»). Holds fixed picks and/or
/// random rules. Section max = sum of its questions' points (random rules draw questions of ONE points
/// value, so the max is deterministic). PassPercent = optional per-section minimum. Attempts snapshot
/// the section (AssessmentAttemptSection), so renaming one never changes an old result.
/// </summary>
public class AssessmentSection : BaseEntity
{
    public int AssessmentId { get; set; }
    public Assessment Assessment { get; set; } = null!;

    public int Order { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }

    /// <summary>Optional minimum % in this section to pass the exam.</summary>
    public int? PassPercent { get; set; }

    public ICollection<AssessmentFixedQuestion> FixedQuestions { get; set; } = new List<AssessmentFixedQuestion>();
    public ICollection<AssessmentCategoryRule> CategoryRules { get; set; } = new List<AssessmentCategoryRule>();
}
