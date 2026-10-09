using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>2026-10-02: snapshot of one question as it was when the attempt started (stem, category,
/// image, explanation, skill type, points) plus the taker's flag. v2: the answers live on its parts.</summary>
public class AssessmentAttemptQuestion : BaseEntity
{
    public int AttemptId { get; set; }
    public AssessmentAttempt Attempt { get; set; } = null!;

    public int AttemptSectionId { get; set; }
    public AssessmentAttemptSection AttemptSection { get; set; } = null!;

    /// <summary>Display order inside the attempt (0-based across sections; shuffled inside a section when the exam says so).</summary>
    public int Order { get; set; }

    /// <summary>The bank question it was copied from (FK, Restrict) — for stats and the "A201"
    /// reference only, never for grading.</summary>
    public int SourceQuestionId { get; set; }
    public AssessmentQuestion SourceQuestion { get; set; } = null!;

    public string CategoryNameSnapshot { get; set; } = string.Empty;
    public string? CategoryNameEnSnapshot { get; set; }
    public string StemSnapshot { get; set; } = string.Empty;
    public string? StemEnSnapshot { get; set; }
    public string? ImagePathSnapshot { get; set; }
    public string? ExplanationSnapshot { get; set; }
    public string? ExplanationEnSnapshot { get; set; }
    public AssessmentSkillType SkillType { get; set; } = AssessmentSkillType.Concept;

    public decimal Points { get; set; }

    /// <summary>Sum of the parts' awarded points; null until every part is graded.</summary>
    public decimal? AwardedPoints { get; set; }

    public bool IsFlagged { get; set; }

    public ICollection<AssessmentAttemptPart> Parts { get; set; } = new List<AssessmentAttemptPart>();
}
