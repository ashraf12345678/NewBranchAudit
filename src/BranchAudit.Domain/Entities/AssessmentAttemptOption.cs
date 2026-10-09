using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>2026-10-02: snapshot of one option of an attempt part (v2: of a PART; v1: of a question).
/// IsCorrect is never sent to the browser before the result is released; IsSelected is the taker's
/// (auto-saved) answer.</summary>
public class AssessmentAttemptOption : BaseEntity
{
    public int AttemptPartId { get; set; }
    public AssessmentAttemptPart AttemptPart { get; set; } = null!;

    public int Order { get; set; }
    public string TextSnapshot { get; set; } = string.Empty;
    public string? TextEnSnapshot { get; set; }
    public bool IsCorrect { get; set; }
    public bool IsSelected { get; set; }
}
