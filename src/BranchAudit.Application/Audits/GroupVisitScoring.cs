using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Audits;

/// <summary>One submitted part of a «زيارة مجمّعة» as the combined score sees it.</summary>
public sealed record GroupScoringPart(int AuditId, bool IncludeInScoring, DateTime VisitDate, IReadOnlyList<ScoreItem> Answers);

/// <param name="CombinedScore">Null when no included part counts toward scoring (every template has
/// IncludeInScoring = false) or no part was submitted.</param>
/// <param name="ResultVisitDate">Latest VisitDate among the parts in the result (null when none).</param>
public sealed record GroupVisitScore(decimal? CombinedScore, int ScoredParts, int SubmittedParts, DateTime? ResultVisitDate);

/// <summary>
/// 2026-10-09: THE «زيارة مجمّعة» combined score — the only place it is calculated (stored once in
/// VisitGroup.CombinedScore by VisitGroupResults; never recomputed anywhere else).
///
/// النتيجة المجمّعة = نفس معادلة التدقيق الواحد (AuditScoreFormula) على كل إجابات الأجزاء المحتسبة مع
/// بعض — أوزان الأسئلة متجمّعة (pooled)، مش متوسط نتائج القوالب ولا نسب كل قالب. أسئلة العدّاد خارج
/// المقام وخصمها بيتطرح (الخصم المتخزّن وقت الإرسال، AuditAnswer.CountDeduction). جزء قالبه
/// IncludeInScoring = false بيظهر في التقرير بس مش داخل في النتيجة؛ لو كل الأجزاء كده → مفيش نتيجة.
///
/// Per-category combined scores are not stored: a category belongs to one template and a template appears
/// once per group, so every category's pooled score IS that part's own AuditCategoryScore.
/// </summary>
public static class GroupVisitScoring
{
    public static GroupVisitScore Calculate(IReadOnlyCollection<GroupScoringPart> submittedParts)
    {
        var scored = submittedParts.Where(p => p.IncludeInScoring).ToList();
        var resultDate = submittedParts.Count == 0 ? (DateTime?)null : submittedParts.Max(p => p.VisitDate);
        decimal? score = scored.Count == 0
            ? null
            : AuditScoreFormula.Score(scored.SelectMany(p => p.Answers));
        return new GroupVisitScore(score, scored.Count, submittedParts.Count, resultDate);
    }

    /// <summary>Loads the stored answers of every submitted, not-cancelled part of the group and calculates.
    /// Reads through the caller's context, so inside a transaction it sees that transaction's saved rows.</summary>
    public static async Task<GroupVisitScore> CalculateAsync(IApplicationDbContext context, int visitGroupId, CancellationToken cancellationToken)
    {
        var parts = await context.Visits
            .Where(v => v.VisitGroupId == visitGroupId && v.AuditId != null && v.CancelledAt == null)
            .Select(v => new { AuditId = v.AuditId!.Value, v.Audit!.VisitDate, v.Audit.Template.IncludeInScoring })
            .ToListAsync(cancellationToken);
        if (parts.Count == 0)
            return Calculate(Array.Empty<GroupScoringPart>());

        var auditIds = parts.Select(p => p.AuditId).ToList();
        var answers = await context.AuditAnswers
            .Where(a => auditIds.Contains(a.AuditId))
            .Select(a => new
            {
                a.AuditId,
                a.Question.QuestionType,
                a.Question.Weight,
                a.Question.PointsPerUnit,
                a.Question.MaxDeduction,
                a.IsChecked,
                a.CountValue,
                a.CountDeduction
            })
            .ToListAsync(cancellationToken);

        return Calculate(parts.Select(p => new GroupScoringPart(
                p.AuditId,
                p.IncludeInScoring,
                p.VisitDate,
                answers.Where(a => a.AuditId == p.AuditId)
                    .Select(a => new ScoreItem(
                        a.QuestionType,
                        a.Weight,
                        a.IsChecked,
                        a.QuestionType != QuestionType.Count ? 0
                            // the deduction stored at submit time; a row from before 2026-10-09 has none and
                            // was scored with the old rule (CountQuestionScoring.CalculateLegacy) — same as the report.
                            : a.CountDeduction ?? CountQuestionScoring.CalculateLegacy(
                                new AuditQuestion { Weight = a.Weight, PointsPerUnit = a.PointsPerUnit, MaxDeduction = a.MaxDeduction },
                                a.CountValue ?? 0).Deduction))
                    .ToList()))
            .ToList());
    }
}
