using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Audits;

/// <summary>How a Count answer's deduction was reached — what the report explains next to the item.</summary>
public enum CountDeductionKind
{
    /// <summary>Count 0 — nothing deducted.</summary>
    None,
    /// <summary>Count 1 — the question's Weight (new rule only).</summary>
    FirstUnit,
    /// <summary>count × PointsPerUnit, under the cap.</summary>
    PerUnit,
    /// <summary>count × PointsPerUnit reached MaxDeduction — the cap was deducted.</summary>
    Capped
}

/// <param name="Max">Null when the question has no cap (should not happen — required on the form).</param>
public sealed record CountDeductionBreakdown(CountDeductionKind Kind, int Count, decimal Weight, decimal PerUnit, decimal? Max, decimal Deduction);

/// <summary>
/// 2026-10-09: THE scoring rule for a Count question — the only place it is written. Used by
/// SubmitAuditCommandHandler (normal submit and «إعادة الزيارة», which share one code path) for
/// AuditAnswer.CountDeduction, Audit.TotalScore and AuditCategoryScore, and by the audit report to
/// explain the number. A Count question deducts points from the Yes/No percentage; it is never part
/// of that percentage's denominator.
///
/// قاعدة سؤال العدّاد (الوزن W، الخصم لكل وحدة U، الحد الأقصى M):
///   العدد 0 → 0 · العدد 1 → W · العدد 2 أو أكتر → min(العدد × U، M)
/// </summary>
public static class CountQuestionScoring
{
    public static CountDeductionBreakdown Calculate(decimal weight, decimal? pointsPerUnit, decimal? maxDeduction, int count)
    {
        var perUnit = pointsPerUnit ?? 0;
        if (count <= 0)
            return new(CountDeductionKind.None, 0, weight, perUnit, maxDeduction, 0);
        if (count == 1)
            return new(CountDeductionKind.FirstUnit, 1, weight, perUnit, maxDeduction, weight);
        return PerUnitOrCapped(weight, perUnit, maxDeduction, count);
    }

    public static CountDeductionBreakdown Calculate(AuditQuestion question, int count) =>
        Calculate(question.Weight, question.PointsPerUnit, question.MaxDeduction, count);

    /// <summary>Points this answer takes off the score — 0 for a Yes/No question.</summary>
    public static decimal Deduction(AuditQuestion question, int count) =>
        question.QuestionType == QuestionType.Count ? Calculate(question, count).Deduction : 0;

    /// <summary>
    /// The rule before 2026-10-09 — min(count × U, M), Weight ignored. NOT used for scoring anything.
    /// Only the report uses it, to explain a Count answer submitted before the change: those rows
    /// have no stored AuditAnswer.CountDeduction, and their stored scores were made with this rule.
    /// </summary>
    public static CountDeductionBreakdown CalculateLegacy(AuditQuestion question, int count)
    {
        var perUnit = question.PointsPerUnit ?? 0;
        return count <= 0
            ? new(CountDeductionKind.None, 0, question.Weight, perUnit, question.MaxDeduction, 0)
            : PerUnitOrCapped(question.Weight, perUnit, question.MaxDeduction, count);
    }

    /// <summary>Question-bank rule: count 2 must never deduct less than count 1 (U × 2 ≥ W).</summary>
    public static bool SecondUnitCoversFirst(decimal weight, decimal pointsPerUnit) => pointsPerUnit * 2 >= weight;

    /// <summary>Question-bank rule: count 1 must not deduct more than the cap (W ≤ M) — otherwise
    /// count 2 (capped at M) would deduct less than count 1.</summary>
    public static bool FirstUnitWithinCap(decimal weight, decimal maxDeduction) => weight <= maxDeduction;

    private static CountDeductionBreakdown PerUnitOrCapped(decimal weight, decimal perUnit, decimal? max, int count)
    {
        var raw = count * perUnit;
        return max.HasValue && raw > max.Value
            ? new(CountDeductionKind.Capped, count, weight, perUnit, max, max.Value)
            : new(CountDeductionKind.PerUnit, count, weight, perUnit, max, raw);
    }
}
