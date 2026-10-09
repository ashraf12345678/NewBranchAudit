using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-09: «زيارة مجمّعة» context on the supervisor's own part cards (Visits/Calendar,
/// Dashboard/SupervisorHome, Visits/Details): each part stays its own card, and this adds the line
/// «مع: أحمد، محمد — 1 من 3 مكتمل» — the OTHER inspectors of the group and how many parts are in.
/// One query for every group on the page.
/// </summary>
public static class VisitGroupContext
{
    public static async Task FillAsync(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        IReadOnlyCollection<ScheduledVisitRow> rows, string currentSupervisorId, CancellationToken ct = default)
    {
        var groupIds = rows.Where(r => r.VisitGroupId.HasValue).Select(r => r.VisitGroupId!.Value).Distinct().ToList();
        if (groupIds.Count == 0)
            return;

        // Parts cancelled with their whole group never reach these lists; a part cancelled by a partial
        // close still counts in "x of y" (it was part of the visit).
        var parts = await context.Visits.AsNoTracking()
            .Where(v => v.VisitGroupId != null && groupIds.Contains(v.VisitGroupId.Value))
            .Select(v => new { GroupId = v.VisitGroupId!.Value, v.SupervisorId, v.IsCompleted })
            .ToListAsync(ct);

        var supervisorIds = parts.Select(p => p.SupervisorId).Distinct().ToList();
        var names = await userManager.Users
            .Where(u => supervisorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        foreach (var row in rows.Where(r => r.VisitGroupId.HasValue))
        {
            var groupParts = parts.Where(p => p.GroupId == row.VisitGroupId).ToList();
            var others = groupParts.Where(p => p.SupervisorId != currentSupervisorId)
                .Select(p => names.GetValueOrDefault(p.SupervisorId) ?? "—")
                .Distinct()
                .ToList();
            row.GroupTotal = groupParts.Count;
            row.GroupCompleted = groupParts.Count(p => p.IsCompleted);
            row.GroupWith = others.Count > 0 ? string.Join("، ", others) : null;
        }
    }

    /// <summary>«مع: أحمد، محمد — 1 من 3 مكتمل» (or just the progress when every part is this supervisor's).</summary>
    public static string Line(ScheduledVisitRow row) =>
        row.GroupWith is null
            ? UiText.T("زيارة مجمّعة — {0} من {1} مكتمل", row.GroupCompleted, row.GroupTotal)
            : UiText.T("زيارة مجمّعة — مع: {0} — {1} من {2} مكتمل", row.GroupWith, row.GroupCompleted, row.GroupTotal);
}
