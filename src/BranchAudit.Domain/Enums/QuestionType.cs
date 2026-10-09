namespace BranchAudit.Domain.Enums;

/// <summary>
/// 2026-09-19: added Count alongside the original (implicit, now explicit) YesNo type. A YesNo
/// question contributes to Audit.TotalScore via the existing weighted-achievement ratio
/// (unchanged). A Count question does not participate in that ratio at all — it instead applies
/// a point deduction on top of the ratio result. See SubmitAuditCommandHandler for the combined
/// formula and why it's structured that way (the two types use genuinely different scoring
/// mechanics, not just a different input widget).
/// </summary>
public enum QuestionType
{
    YesNo = 0,
    Count = 1
}
