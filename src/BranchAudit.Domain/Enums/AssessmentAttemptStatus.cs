namespace BranchAudit.Domain.Enums;

/// <summary>
/// 2026-10-02 (v2): InProgress → AwaitingGrading (only when the attempt has manual parts: Written /
/// ChoiceWithJustification) → Graded → Released. Without manual parts submit goes straight to Graded,
/// and on to Released when the exam shows results immediately. Released ⇔ ResultReleasedAt != null.
/// </summary>
public enum AssessmentAttemptStatus
{
    InProgress = 0,
    AwaitingGrading = 1,
    Graded = 2,
    Released = 3
}
