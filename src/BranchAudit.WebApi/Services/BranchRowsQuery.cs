using BranchAudit.WebApi.Authorization;
using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// One BranchRow per active branch (name/area, branch-manager name+email, last audit score,
/// open tickets count). Was DashboardController.BuildBranchRowsAsync, which ran two queries per
/// branch (N+1); moved here and made set-based on 2026-09-29 (QualityManager dashboard redesign)
/// — same rows, same order, 4 queries total regardless of branch count. Used by Dashboard/Index
/// (every role), Dashboard/BranchesOverview and the QualityManager dashboard's branch table.
/// 2026-10-02 («مراقبة الفروع»): + code, manager phone (instead of email), previous scored audit's
/// score, pending branch WorkTasks and days since the last visit — still 5 queries, no N+1.
/// </summary>
public static class BranchRowsQuery
{
    public static async Task<List<BranchRow>> BuildAsync(
        IApplicationDbContext context, UserManager<ApplicationUser> userManager, CancellationToken cancellationToken = default)
    {
        var branches = await context.Branches
            .Where(b => b.IsActive)
            .OrderBy(b => b.Name)
            .Select(b => new { b.Id, b.Name, b.NameEn, b.Code, b.City })
            .ToListAsync(cancellationToken);

        // مدير كل فرع، لو موجود: مستخدمين بدور BranchManager مربوطين بالفرع عن طريق ManagedBranchId
        var branchManagers = await PermissionHolders.UsersAsync(context, userManager, Policies.ViewBranchHome, cancellationToken);
        var managerByBranchId = branchManagers
            .Where(u => u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        // آخر تدقيقين محتسبين لكل فرع (الأحدث SubmittedAt، والـ Id يفك التعادل) — استعلام واحد لكل
        // الفروع. الأول = آخر سكور/تقرير/زيارة، والتاني = السكور السابق (سهم التغيير في مراقبة الفروع).
        var lastTwoByBranch = (await LatestAuditsPerBranch(context, 2)
                .Select(a => new { a.BranchId, a.Id, a.IsGroup, a.TotalScore, a.VisitDate, a.SubmittedAt })
                .ToListAsync(cancellationToken))
            .GroupBy(a => a.BranchId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id).ToList());

        var openTicketsByBranch = await context.Tickets
            .Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .GroupBy(t => t.BranchId)
            .Select(g => new { BranchId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.BranchId, x => x.Count, cancellationToken);

        // مهام الفروع اللي لسه متنفذتش (نسخ "فرع معين" و"كل الفروع" — الاتنين عليهم BranchId).
        var openTasksByBranch = await context.WorkTasks
            .Where(t => t.BranchId != null && t.Status != WorkTaskStatus.Done && !t.IsArchived)
            .GroupBy(t => t.BranchId!.Value)
            .Select(g => new { BranchId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.BranchId, x => x.Count, cancellationToken);

        var today = AppClock.Today;

        return branches.Select(branch =>
        {
            managerByBranchId.TryGetValue(branch.Id, out var manager);
            lastTwoByBranch.TryGetValue(branch.Id, out var lastTwo);
            var lastAudit = lastTwo?[0];
            var previousAudit = lastTwo?.Count > 1 ? lastTwo[1] : null;
            return new BranchRow
            {
                BranchId = branch.Id,
                BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
                BranchCode = branch.Code,
                AreaRegion = branch.City,
                BranchManagerName = manager?.FullName,
                BranchManagerPhone = manager?.PhoneNumber,
                LastScore = lastAudit?.TotalScore,
                LastAuditId = lastAudit is { IsGroup: false } ? lastAudit.Id : null,
                LastVisitGroupId = lastAudit is { IsGroup: true } ? lastAudit.Id : null,
                LastVisitDate = lastAudit?.VisitDate,
                PreviousScore = previousAudit?.TotalScore,
                DaysSinceLastVisit = lastAudit is null ? null
                    : today.DayNumber - DateOnly.FromDateTime(lastAudit.VisitDate).DayNumber,
                OpenTicketsCount = openTicketsByBranch.GetValueOrDefault(branch.Id),
                OpenTasksCount = openTasksByBranch.GetValueOrDefault(branch.Id)
            };
        }).ToList();
    }

    /// <summary>
    /// Each active branch's latest <paramref name="perBranch"/> audits (newest SubmittedAt first,
    /// Id breaks ties) as one SQL query — a correlated "fewer than N newer audits" count stands in
    /// for ROW_NUMBER(), which EF Core 8 LINQ can't express.
    /// 2026-10-02: scored audits only (AuditRules.Scored) — an audit from a template with
    /// IncludeInScoring = false is never a branch's "latest score", trend point or heatmap row.
    /// 2026-10-09: now scored RESULTS (Application.Audits.ScoredResults.LatestPerBranch): a closed «زيارة
    /// مجمّعة» is one result with its combined score, and its parts' audits never appear. Callers that read
    /// per-audit rows of a result (category scores, answers) go through ScoredResults.AuditIdsAsync.
    /// </summary>
    public static IQueryable<ScoredResult> LatestAuditsPerBranch(IApplicationDbContext context, int perBranch) =>
        ScoredResults.LatestPerBranch(context, perBranch);
}
