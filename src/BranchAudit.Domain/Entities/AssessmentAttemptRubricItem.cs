using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>2026-10-02 (v2): snapshot of one rubric item of an attempt part + the points the grader gave it.</summary>
public class AssessmentAttemptRubricItem : BaseEntity
{
    public int AttemptPartId { get; set; }
    public AssessmentAttemptPart AttemptPart { get; set; } = null!;

    public int Order { get; set; }
    public string TextSnapshot { get; set; } = string.Empty;
    public string? TextEnSnapshot { get; set; }
    public decimal Points { get; set; }
    public string? ModelAnswer { get; set; }
    public string? ModelAnswerEn { get; set; }

    /// <summary>0 … Points in 0.5 steps; null = not graded yet.</summary>
    public decimal? AwardedPoints { get; set; }
}
