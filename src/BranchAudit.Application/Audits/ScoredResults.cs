using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Audits;

/// <summary>One scored result: a single audit, or a closed «زيارة مجمّعة» counted once.</summary>
public sealed class ScoredResult
{
    /// <summary>Audit.Id, or VisitGroup.Id when <see cref="IsGroup"/>.</summary>
    public int Id { get; set; }
    public bool IsGroup { get; set; }
    public int BranchId { get; set; }

    /// <summary>Audit.VisitDate, or VisitGroup.ResultVisitDate (the latest part's VisitDate).</summary>
    public DateTime VisitDate { get; set; }

    /// <summary>Audit.SubmittedAt, or VisitGroup.ClosedAt.</summary>
    public DateTime SubmittedAt { get; set; }

    /// <summary>Audit.TotalScore, or VisitGroup.CombinedScore.</summary>
    public decimal TotalScore { get; set; }
}

/// <summary>
/// 2026-10-09: THE source of "scored results" for every score aggregate — dashboards, branch averages,
/// rankings, trends, KPIs, the audits-list average. Replaces querying Audits.Scored() directly:
///   • a single (non-group) audit counts exactly as before (its template must have IncludeInScoring);
///   • a «زيارة مجمّعة» counts ONCE, with its stored combined score, and only once it is closed with a score
///     (Completed / ClosedPartial, CombinedScore not null); its parts' own audits never count;
///   • a group not closed yet contributes nothing.
/// Translates to SQL (UNION ALL). Lists that just show or open audits (reports, History, Audits/Index rows)
/// keep using Audits.
/// </summary>
public static class ScoredResults
{
    /// <param name="supervisorId">Only this supervisor's results: their single audits, and the closed groups
    /// in which they submitted a part (the group's combined result counts once for each of its inspectors).</param>
    public static IQueryable<ScoredResult> Of(IApplicationDbContext context, string? supervisorId = null)
    {
        // Captured as variables so EF inlines them inside the lambdas below.
        var visits = context.Visits;
        var audits = context.Audits.Scored()
            .Where(a => !visits.Any(v => v.AuditId == a.Id && v.VisitGroupId != null));
        var groups = context.VisitGroups
            .Where(g => g.CancelledAt == null && g.Status != VisitGroupStatus.InProgress
                        && g.CombinedScore != null && g.ResultVisitDate != null && g.ClosedAt != null);

        if (supervisorId is not null)
        {
            audits = audits.Where(a => a.SupervisorId == supervisorId);
            groups = groups.Where(g => g.Parts.Any(p => p.SupervisorId == supervisorId && p.AuditId != null));
        }

        return audits
            .Select(a => new ScoredResult
            {
                Id = a.Id,
                IsGroup = false,
                BranchId = a.BranchId,
                VisitDate = a.VisitDate,
                SubmittedAt = a.SubmittedAt,
                TotalScore = a.TotalScore
            })
            .Concat(groups.Select(g => new ScoredResult
            {
                Id = g.Id,
                IsGroup = true,
                BranchId = g.BranchId,
                VisitDate = g.ResultVisitDate!.Value,
                SubmittedAt = g.ClosedAt!.Value,
                TotalScore = g.CombinedScore!.Value
            }));
    }

    /// <summary>Results of active branches only (every branch-level dashboard).</summary>
    public static IQueryable<ScoredResult> OfActiveBranches(IApplicationDbContext context)
    {
        var branches = context.Branches;
        return Of(context).Where(r => branches.Any(b => b.Id == r.BranchId && b.IsActive));
    }

    /// <summary>
    /// Each active branch's latest <paramref name="perBranch"/> results (newest SubmittedAt first, Id breaks
    /// ties) as one SQL query — the same correlated "fewer than N newer" count BranchRowsQuery used on audits.
    /// </summary>
    public static IQueryable<ScoredResult> LatestPerBranch(IApplicationDbContext context, int perBranch)
    {
        var scored = OfActiveBranches(context);
        return scored.Where(a => scored.Count(b => b.BranchId == a.BranchId
            && (b.SubmittedAt > a.SubmittedAt || (b.SubmittedAt == a.SubmittedAt && b.Id > a.Id))) < perBranch);
    }

    /// <summary>
    /// The audits behind each result — for drill-downs that read per-audit rows (AuditCategoryScores,
    /// AuditAnswers): a single audit is itself; a group is its submitted parts whose template counts toward
    /// scoring (the same parts its combined score was calculated from).
    /// </summary>
    public static async Task<Dictionary<(bool IsGroup, int Id), List<int>>> AuditIdsAsync(IApplicationDbContext context,
        IEnumerable<(bool IsGroup, int Id)> results, CancellationToken cancellationToken)
    {
        var list = results.Distinct().ToList();
        var map = list.Where(r => !r.IsGroup).ToDictionary(r => r, r => new List<int> { r.Id });
        var groupIds = list.Where(r => r.IsGroup).Select(r => r.Id).ToList();
        if (groupIds.Count > 0)
        {
            var parts = await context.Visits
                .Where(v => v.VisitGroupId != null && groupIds.Contains(v.VisitGroupId.Value)
                            && v.AuditId != null && v.CancelledAt == null && v.Audit!.Template.IncludeInScoring)
                .Select(v => new { GroupId = v.VisitGroupId!.Value, AuditId = v.AuditId!.Value })
                .ToListAsync(cancellationToken);
            foreach (var id in groupIds)
                map[(true, id)] = parts.Where(p => p.GroupId == id).Select(p => p.AuditId).ToList();
        }
        return map;
    }
}
