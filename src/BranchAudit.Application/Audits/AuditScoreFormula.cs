using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Audits;

/// <summary>One answer as the score formula sees it. <paramref name="CountDeduction"/> = the points a
/// Count answer takes off (CountQuestionScoring); ignored for a YesNo answer.</summary>
public readonly record struct ScoreItem(QuestionType Type, decimal Weight, bool IsChecked, decimal CountDeduction);

/// <summary>
/// 2026-10-09: THE score formula, written once (moved out of SubmitAuditCommandHandler unchanged, so the
/// «زيارة مجمّعة» combined score — GroupVisitScoring — uses exactly the same one):
///   YesNo:  base = achieved weight / total weight × 100, rounded to 2 decimals (100 when there is no
///           YesNo question at all).
///   Count:  never in that denominator — their deductions are subtracted from base afterwards.
///   score = round(max(0, base − deductions), 2).
/// Used for Audit.TotalScore, each AuditCategoryScore and VisitGroup.CombinedScore.
/// </summary>
public static class AuditScoreFormula
{
    public static decimal Score(decimal totalYesNoWeight, decimal achievedYesNoWeight, decimal totalCountDeduction)
    {
        var baseScore = totalYesNoWeight == 0 ? 100m : Math.Round(achievedYesNoWeight / totalYesNoWeight * 100, 2);
        return Math.Round(Math.Max(0, baseScore - totalCountDeduction), 2);
    }

    /// <summary>The formula over a set of answers (one per question).</summary>
    public static decimal Score(IEnumerable<ScoreItem> answers)
    {
        decimal total = 0, achieved = 0, deduction = 0;
        foreach (var a in answers)
        {
            if (a.Type == QuestionType.Count)
            {
                deduction += a.CountDeduction;
            }
            else
            {
                total += a.Weight;
                if (a.IsChecked)
                    achieved += a.Weight;
            }
        }
        return Score(total, achieved, deduction);
    }
}
