using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Tickets;

/// <summary>
/// 2026-10-02: the severity of an auto-generated ticket, from how many times the same question was
/// answered negatively at the same branch (AuditAnswer.OccurrenceCount, this time included).
/// Extracted from SubmitAuditCommandHandler so the Branch Manager home page («بنود بتتكرر في فرعك»)
/// predicts the next escalation with exactly the same rule.
/// </summary>
public static class TicketSeverityRules
{
    /// <summary>
    /// أول مرة = Low، تاني مرة = Medium، تالت مرة وأكتر = High.
    /// لو السؤال له DefaultSeverity أعلى من المحسوب تلقائيًا، ناخد الأعلى.
    /// </summary>
    public static SeverityLevel ForOccurrence(int occurrenceCount, SeverityLevel? questionDefault)
    {
        var byOccurrence = occurrenceCount switch
        {
            1 => SeverityLevel.Low,
            2 => SeverityLevel.Medium,
            _ => SeverityLevel.High
        };

        if (questionDefault.HasValue && questionDefault.Value > byOccurrence)
            return questionDefault.Value;

        return byOccurrence;
    }

    /// <summary>
    /// The severity one more negative answer would get, when it is higher than the severity of the
    /// latest one (<paramref name="negativeCountSoFar"/> = negative answers so far at the branch);
    /// null when the next one wouldn't escalate.
    /// </summary>
    public static SeverityLevel? NextEscalation(int negativeCountSoFar, SeverityLevel? questionDefault)
    {
        var next = ForOccurrence(negativeCountSoFar + 1, questionDefault);
        if (negativeCountSoFar < 1)
            return next;
        return next > ForOccurrence(negativeCountSoFar, questionDefault) ? next : null;
    }
}
