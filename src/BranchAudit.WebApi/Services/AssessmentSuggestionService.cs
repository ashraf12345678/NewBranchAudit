using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>A branch whose recent scored audits are weak in one audit category.</summary>
public sealed record WeakBranch(int BranchId, string BranchName, decimal? LastCategoryScore, int AuditsWithFailures, int AuditsConsidered);

/// <summary>
/// 2026-10-02: Employee Assessments ↔ audits link (spec section 6) — READ-ONLY hints, never scoring.
/// An AssessmentCategory may name an audit category (RelatedAuditCategoryName, matched against
/// AuditCategory.Name). A branch is "weak" in it when, over its last ≤ 5 scored audits
/// (BranchRowsQuery.LatestAuditsPerBranch — AuditRules.Scored, active branches):
///   • that category's score in the latest audit is below 75 (the ScoreRating "high risk" line), or
///   • one of that category's questions was answered negatively in ≥ 2 of those audits.
/// A fixed number of queries whatever the branch count.
/// </summary>
public interface IAssessmentSuggestionService
{
    /// <summary>Weak branches per audit category name (only names that have at least one).</summary>
    Task<Dictionary<string, List<WeakBranch>>> WeakBranchesAsync(IEnumerable<string> auditCategoryNames, CancellationToken ct = default);

    /// <summary>The audit category names linked to an exam's question categories (fixed picks or random rules).</summary>
    Task<List<string>> RelatedNamesForCategoriesAsync(IEnumerable<int> assessmentCategoryIds, CancellationToken ct = default);

    /// <summary>Same, for a saved exam.</summary>
    Task<List<string>> RelatedNamesForExamAsync(int assessmentId, CancellationToken ct = default);
}

public class AssessmentSuggestionService : IAssessmentSuggestionService
{
    public const int RecentAudits = 5;
    public const decimal WeakScore = 75;
    private const int MinRepeats = 2;

    private readonly IApplicationDbContext _context;

    public AssessmentSuggestionService(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<List<string>> RelatedNamesForCategoriesAsync(IEnumerable<int> assessmentCategoryIds, CancellationToken ct = default)
    {
        var ids = assessmentCategoryIds.Distinct().ToList();
        if (ids.Count == 0) return new List<string>();
        return await _context.AssessmentCategories
            .Where(c => ids.Contains(c.Id) && c.RelatedAuditCategoryName != null)
            .Select(c => c.RelatedAuditCategoryName!)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<List<string>> RelatedNamesForExamAsync(int assessmentId, CancellationToken ct = default)
    {
        var exam = await _context.Assessments.Where(a => a.Id == assessmentId)
            .Select(a => new
            {
                FixedCategories = a.FixedQuestions.Select(f => f.Question.CategoryId).ToList(),
                RuleCategories = a.CategoryRules.Select(r => r.CategoryId).ToList()
            })
            .FirstOrDefaultAsync(ct);
        if (exam is null) return new List<string>();
        return await RelatedNamesForCategoriesAsync(exam.FixedCategories.Concat(exam.RuleCategories), ct);
    }

    public async Task<Dictionary<string, List<WeakBranch>>> WeakBranchesAsync(IEnumerable<string> auditCategoryNames, CancellationToken ct = default)
    {
        var names = auditCategoryNames.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        var result = new Dictionary<string, List<WeakBranch>>();
        if (names.Count == 0) return result;

        // 2026-10-09: scored RESULTS (a closed «زيارة مجمّعة» = one result); a group's category scores and
        // failures come from its scored parts' audits (ScoredResults.AuditIdsAsync).
        var recent = await BranchRowsQuery.LatestAuditsPerBranch(_context, RecentAudits)
            .Select(a => new { a.Id, a.IsGroup, a.BranchId, a.SubmittedAt })
            .ToListAsync(ct);
        if (recent.Count == 0) return result;

        var branchIds = recent.Select(a => a.BranchId).Distinct().ToList();
        var branchNames = (await _context.Branches
                .Where(b => branchIds.Contains(b.Id))
                .Select(b => new { b.Id, b.Name, b.NameEn })
                .ToListAsync(ct))
            .ToDictionary(b => b.Id, b => UiLanguage.Pick(b.Name, b.NameEn));
        var auditIdsByResult = await ScoredResults.AuditIdsAsync(_context, recent.Select(a => (a.IsGroup, a.Id)), ct);
        List<int> AuditsOf(bool isGroup, int id) => auditIdsByResult.GetValueOrDefault((isGroup, id)) ?? new List<int>();

        var byBranch = recent.GroupBy(a => a.BranchId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id).ToList());
        var latestIds = byBranch.Values.SelectMany(l => AuditsOf(l[0].IsGroup, l[0].Id)).ToList();
        var recentIds = recent.SelectMany(a => AuditsOf(a.IsGroup, a.Id)).ToList();

        var latestScores = await _context.AuditCategoryScores
            .Where(s => latestIds.Contains(s.AuditId) && names.Contains(s.Category.Name))
            .Select(s => new { s.AuditId, s.Category.Name, s.Score })
            .ToListAsync(ct);

        var failures = await _context.AuditAnswers
            .Where(a => recentIds.Contains(a.AuditId) && !a.IsChecked && names.Contains(a.Question.Category.Name))
            .Select(a => new { a.AuditId, a.QuestionId, a.Question.Category.Name })
            .ToListAsync(ct);

        foreach (var name in names)
        {
            var weak = new List<WeakBranch>();
            foreach (var (branchId, results) in byBranch)
            {
                // audit id → the result it belongs to (a group's parts all map to the group)
                var resultOf = results
                    .SelectMany((r, i) => AuditsOf(r.IsGroup, r.Id).Select(auditId => (auditId, i)))
                    .ToDictionary(x => x.auditId, x => x.i);
                var latestAudits = AuditsOf(results[0].IsGroup, results[0].Id).ToHashSet();
                var score = latestScores.FirstOrDefault(s => latestAudits.Contains(s.AuditId) && s.Name == name)?.Score;
                var branchFailures = failures.Where(f => f.Name == name && resultOf.ContainsKey(f.AuditId)).ToList();
                var repeated = branchFailures.GroupBy(f => f.QuestionId).Any(g => g.Select(f => resultOf[f.AuditId]).Distinct().Count() >= MinRepeats);
                if ((score is decimal s && s < WeakScore) || repeated)
                {
                    weak.Add(new WeakBranch(branchId, branchNames.GetValueOrDefault(branchId, string.Empty), score,
                        branchFailures.Select(f => resultOf[f.AuditId]).Distinct().Count(), results.Count));
                }
            }
            if (weak.Count > 0)
                result[name] = weak.OrderByDescending(w => w.AuditsWithFailures).ThenBy(w => w.LastCategoryScore ?? 100).ToList();
        }

        return result;
    }
}
