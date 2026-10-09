using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>2026-10-02 (v2): snapshot of an exam section as it was when the attempt started (name,
/// minimum %, max points) plus its graded score.</summary>
public class AssessmentAttemptSection : BaseEntity
{
    public int AttemptId { get; set; }
    public AssessmentAttempt Attempt { get; set; } = null!;

    public int Order { get; set; }
    public string NameSnapshot { get; set; } = string.Empty;
    public string? NameEnSnapshot { get; set; }
    public int? PassPercent { get; set; }

    /// <summary>Sum of the points of the questions drawn into this section.</summary>
    public decimal MaxPoints { get; set; }

    /// <summary>Awarded points (null until graded).</summary>
    public decimal? Score { get; set; }

    /// <summary>A red-line part of this section was failed — «عدم اجتياز (خط أحمر)».</summary>
    public bool RedLineFailed { get; set; }

    public ICollection<AssessmentAttemptQuestion> Questions { get; set; } = new List<AssessmentAttemptQuestion>();
}
