using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-13: THE network score («مؤشر الامتثال العام» on the QM home, «المؤشر العام» on the executive home).
/// A snapshot at time T = the average over active branches of each branch's LATEST scored result submitted
/// before T (ScoredResults: a closed «زيارة مجمّعة» is one result; newest SubmittedAt, Id breaks ties).
/// Branches with no result before T are left out. All snapshots come from ONE SQL query (the time list goes
/// in as an OPENJSON parameter). Moved verbatim out of QualityDashboardService.LoadComplianceAsync so both
/// homes share one formula — never write a second copy.
/// </summary>
public static class NetworkScoreSnapshots
{
    public sealed record Snapshot(decimal Average, int Branches);

    /// <param name="timesUtc">Snapshot instants (UTC). Each one present in the result has ≥ 1 branch.</param>
    /// <param name="branchIds">Optional extra filter (e.g. one city's branches); null = every active branch.</param>
    public static async Task<Dictionary<DateTime, Snapshot>> AtAsync(IApplicationDbContext context, IReadOnlyCollection<DateTime> timesUtc,
        IReadOnlyCollection<int>? branchIds = null, CancellationToken ct = default)
    {
        var snapshotTimes = timesUtc.Distinct().ToList();
        // a variable, so EF can inline it inside the lambda below
        var scored = ScoredResults.OfActiveBranches(context);
        if (branchIds is not null)
        {
            var ids = branchIds.ToList();
            scored = scored.Where(a => ids.Contains(a.BranchId));
        }

        var snapshots = await scored
            .SelectMany(a => snapshotTimes
                .Where(t => a.SubmittedAt < t
                    && !scored.Any(b => b.BranchId == a.BranchId && b.SubmittedAt < t
                        && (b.SubmittedAt > a.SubmittedAt || (b.SubmittedAt == a.SubmittedAt && b.Id > a.Id))))
                .Select(t => new { T = t, a.TotalScore }))
            .GroupBy(x => x.T)
            .Select(g => new { T = g.Key, Avg = g.Average(x => x.TotalScore), Branches = g.Count() })
            .ToListAsync(ct);
        return snapshots.ToDictionary(s => s.T, s => new Snapshot(s.Avg, s.Branches));
    }
}
