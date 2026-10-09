using System.Globalization;
using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Visits;

/// <summary>
/// 2026-10-09: storing a «زيارة مجمّعة» result — the only writer of VisitGroup.CombinedScore /
/// ResultVisitDate / Status (Completed, ClosedPartial). The number itself always comes from
/// GroupVisitScoring. Callers run it inside their own transaction, after the parts' answers were saved.
/// </summary>
public static class VisitGroupResults
{
    /// <summary>
    /// Called by SubmitAuditCommandHandler after a part's audit was saved (same transaction):
    ///   • normal submit: when this was the last open part, store the result → Completed. Returns the
    ///     group so the caller notifies the QualityManagers after the commit; null otherwise.
    ///   • «إعادة الزيارة» of a part of a CLOSED group: recompute and re-store the result (status, partial
    ///     flag and close info unchanged). Returns null (no new notification).
    /// </summary>
    public static async Task<VisitGroup?> AfterPartSubmittedAsync(IApplicationDbContext context, int visitGroupId, bool isRevisit,
        CancellationToken cancellationToken)
    {
        var group = await context.VisitGroups
            .Include(g => g.Parts)
            .Include(g => g.Branch)
            .FirstAsync(g => g.Id == visitGroupId, cancellationToken);
        if (group.IsCancelled)
            return null;

        if (isRevisit)
        {
            if (group.IsClosed)
                await StoreScoreAsync(context, group, cancellationToken);
            return null;
        }

        var open = group.Parts.Where(p => p.CancelledAt == null).ToList();
        if (group.Status != VisitGroupStatus.InProgress || open.Count == 0 || open.Any(p => !p.IsCompleted))
            return null;

        await StoreScoreAsync(context, group, cancellationToken);
        group.Status = VisitGroupStatus.Completed;
        group.IsPartial = false;
        group.ClosedAt = DateTime.UtcNow;
        group.ClosedByUserId = null;
        return group;
    }

    /// <summary>«إقفال بالأجزاء المكتملة» (CloseVisitGroupCommandHandler): the parts still missing are
    /// cancelled, the result is computed from the submitted ones and flagged partial.</summary>
    public static async Task ClosePartialAsync(IApplicationDbContext context, VisitGroup group, string userId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        foreach (var part in group.Parts.Where(p => p.CancelledAt == null && !p.IsCompleted && p.AuditId == null))
        {
            part.CancelledAt = now;
            part.CancelledByUserId = userId;
        }
        await context.SaveChangesAsync(cancellationToken); // the score reads the parts from the database

        await StoreScoreAsync(context, group, cancellationToken);
        group.Status = VisitGroupStatus.ClosedPartial;
        group.IsPartial = true;
        group.ClosedAt = now;
        group.ClosedByUserId = userId;
    }

    /// <summary>The stored notification text (Arabic, like every stored notification).</summary>
    public static string ResultMessage(VisitGroup group)
    {
        var date = group.ScheduledDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var score = group.CombinedScore is decimal s ? s.ToString("0.##", CultureInfo.InvariantCulture) + "%" : "غير محتسبة";
        return group.IsPartial
            ? $"تم إقفال الزيارة المجمّعة لفرع {group.Branch.Name} بتاريخ {date} بالأجزاء المكتملة — النتيجة (جزئية): {score}"
            : $"اكتملت الزيارة المجمّعة لفرع {group.Branch.Name} بتاريخ {date} — النتيجة المجمّعة: {score}";
    }

    private static async Task StoreScoreAsync(IApplicationDbContext context, VisitGroup group, CancellationToken cancellationToken)
    {
        var result = await GroupVisitScoring.CalculateAsync(context, group.Id, cancellationToken);
        group.CombinedScore = result.CombinedScore;
        group.ResultVisitDate = result.ResultVisitDate;
    }
}
