using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>The latest released exam result of a branch's current manager.</summary>
public sealed record LastExamResult(decimal ScorePercent, bool Passed, DateTime SubmittedAt);

/// <summary>
/// 2026-10-02: Employee Assessments — read-only «آخر امتحان: X%» for the «مراقبة الفروع» cards and the
/// branch profile. It follows the branch's CURRENT manager (ApplicationUser.ManagedBranchId), uses
/// released results only, and never touches any branch/visit score. Two queries for any number of branches.
/// </summary>
public static class AssessmentQueries
{
    public static async Task<Dictionary<int, LastExamResult>> LastResultByBranchAsync(IApplicationDbContext context,
        IQueryable<ApplicationUser> users, IReadOnlyCollection<int>? branchIds = null, CancellationToken ct = default)
    {
        var managersQuery = users.Where(u => u.IsActive && u.ManagedBranchId != null);
        if (branchIds is not null) managersQuery = managersQuery.Where(u => branchIds.Contains(u.ManagedBranchId!.Value));
        var managers = await managersQuery.Select(u => new { u.Id, BranchId = u.ManagedBranchId!.Value }).ToListAsync(ct);
        if (managers.Count == 0) return new Dictionary<int, LastExamResult>();

        var userIds = managers.Select(m => m.Id).ToList();
        var attempts = await context.AssessmentAttempts.AsNoTracking()
            .Where(t => t.SubmittedAt != null && t.ResultReleasedAt != null && t.Assignment.CancelledAt == null
                && userIds.Contains(t.Assignment.AssignedToUserId))
            .Select(t => new { t.Assignment.AssignedToUserId, SubmittedAt = t.SubmittedAt!.Value, t.ScorePercent, t.Passed })
            .ToListAsync(ct);
        var latestByUser = attempts.GroupBy(a => a.AssignedToUserId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.SubmittedAt).First());

        var result = new Dictionary<int, LastExamResult>();
        foreach (var m in managers)
        {
            if (!latestByUser.TryGetValue(m.Id, out var a)) continue;
            // a branch with two managers: keep the most recent result
            if (!result.TryGetValue(m.BranchId, out var existing) || existing.SubmittedAt < a.SubmittedAt)
                result[m.BranchId] = new LastExamResult(a.ScorePercent, a.Passed, a.SubmittedAt);
        }
        return result;
    }
}
