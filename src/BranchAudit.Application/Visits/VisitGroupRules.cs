using System.Linq.Expressions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Common.Services;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Visits;

/// <summary>One row of a «زيارة مجمّعة»: the template and the supervisor («المفتش») who fills it.</summary>
public sealed record VisitGroupRow(int TemplateId, string SupervisorId);

/// <summary>
/// 2026-10-09: «زيارة مجمّعة» rules shared by Application (create / cancel / close / reschedule / submit)
/// and WebApi (lists, recurrence top-up, group page) — written once, like VisitRules.
/// </summary>
public static class VisitGroupRules
{
    /// <summary>The form's minimum — also enforced by the validator and the handler.</summary>
    public const int MinRows = 2;

    /// <summary>Recurrence materialization window — the same ~3 months a recurring single visit uses.</summary>
    private const int MonthsAhead = 3;

    public static IQueryable<VisitGroup> NotCancelled(this IQueryable<VisitGroup> groups) =>
        groups.Where(g => g.CancelledAt == null);

    /// <summary>«ناقصة»: still open, and a not-cancelled part is still not submitted after its own date.
    /// Translates to SQL.</summary>
    public static Expression<Func<VisitGroup, bool>> IsIncompleteExpression(DateOnly today) =>
        g => g.CancelledAt == null && g.Status == VisitGroupStatus.InProgress
             && g.Parts.Any(p => p.CancelledAt == null && !p.IsCompleted && p.ScheduledDate < today);

    /// <summary>The same rule on a group loaded with its Parts.</summary>
    public static bool IsIncomplete(VisitGroup group, DateOnly today) =>
        !group.IsCancelled && group.Status == VisitGroupStatus.InProgress
        && group.Parts.Any(p => p.CancelledAt == null && !p.IsCompleted && p.ScheduledDate < today);

    /// <summary>Cancellable occurrence: not cancelled, still open, and no part submitted (a completed part
    /// can never be cancelled — the existing visit rule — so neither can its group).</summary>
    public static IQueryable<VisitGroup> Cancellable(this IQueryable<VisitGroup> groups) =>
        groups.Where(g => g.CancelledAt == null && g.Status == VisitGroupStatus.InProgress
                          && !g.Parts.Any(p => p.IsCompleted || p.AuditId != null));

    /// <summary>Server-side row checks (the validator runs the same ones on the posted command):
    /// at least <see cref="MinRows"/> rows, every row complete, no template twice. The same supervisor may
    /// take several rows. Returns the Arabic error, or null.</summary>
    public static string? ValidateRows(IReadOnlyCollection<VisitGroupRow> rows)
    {
        if (rows.Count < MinRows)
            return "الزيارة المجمّعة لازم يكون فيها قالبين على الأقل.";
        if (rows.Any(r => r.TemplateId <= 0 || string.IsNullOrWhiteSpace(r.SupervisorId)))
            return "كل صف لازم يكون فيه قالب ومفتش.";
        if (rows.GroupBy(r => r.TemplateId).Any(g => g.Count() > 1))
            return "نفس القالب مينفعش يتكرر في نفس الزيارة المجمّعة.";
        return null;
    }

    /// <summary>A new occurrence with one part per row (not saved). Parts are never recurring themselves.</summary>
    public static VisitGroup NewOccurrence(int branchId, DateOnly date, string createdByUserId,
        RecurrenceType recurrenceType, Guid? recurrenceGroupId, IEnumerable<VisitGroupRow> rows)
    {
        var group = new VisitGroup
        {
            BranchId = branchId,
            ScheduledDate = date,
            CreatedByUserId = createdByUserId,
            RecurrenceType = recurrenceType,
            RecurrenceGroupId = recurrenceGroupId,
            Status = VisitGroupStatus.InProgress
        };
        foreach (var row in rows)
        {
            group.Parts.Add(new Visit
            {
                SupervisorId = row.SupervisorId,
                BranchId = branchId,
                TemplateId = row.TemplateId,
                ScheduledDate = date,
                CreatedByUserId = createdByUserId,
                RecurrenceType = RecurrenceType.None,
                IsCompleted = false
            });
        }
        return group;
    }

    /// <summary>
    /// The first batch of a new group: the first occurrence plus (when recurring) every occurrence in the
    /// next ~3 months, all sharing one RecurrenceGroupId — the same window VisitsController.Create uses for
    /// a recurring single visit. Added to the context, not saved. Returns the first occurrence.
    /// </summary>
    public static VisitGroup AddSeries(IApplicationDbContext context, int branchId, DateOnly firstDate, string createdByUserId,
        RecurrenceType recurrenceType, IReadOnlyCollection<VisitGroupRow> rows)
    {
        Guid? seriesId = recurrenceType == RecurrenceType.None ? null : Guid.NewGuid();
        var first = NewOccurrence(branchId, firstDate, createdByUserId, recurrenceType, seriesId, rows);
        context.VisitGroups.Add(first);
        foreach (var d in VisitRecurrenceGenerator.GenerateOccurrences(firstDate, firstDate.AddMonths(MonthsAhead), recurrenceType))
            context.VisitGroups.Add(NewOccurrence(branchId, d, createdByUserId, recurrenceType, seriesId, rows));
        return first;
    }

    /// <summary>
    /// Extends a recurring group series by another ~3 months after its furthest occurrence (cancelled ones
    /// included — a cancelled date is never regenerated) — unless the series was stopped (any occurrence
    /// has RecurrenceEndDate). The rows are copied from that furthest occurrence's parts, so a part
    /// reassigned there carries on. Shared by the submit-time top-up (SubmitAuditCommandHandler) and the
    /// lazy one (WebApi VisitRecurrenceService). Added to the context, not saved. Returns how many were added.
    /// </summary>
    public static async Task<int> ExtendSeriesAsync(IApplicationDbContext context, Guid recurrenceGroupId, CancellationToken cancellationToken)
    {
        var occurrences = context.VisitGroups.Where(g => g.RecurrenceGroupId == recurrenceGroupId);
        if (await occurrences.AnyAsync(g => g.RecurrenceEndDate != null, cancellationToken))
            return 0;

        var last = await occurrences
            .Include(g => g.Parts)
            .OrderByDescending(g => g.ScheduledDate).ThenByDescending(g => g.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null || last.RecurrenceType == RecurrenceType.None)
            return 0;

        var rows = last.Parts.OrderBy(p => p.Id)
            .GroupBy(p => p.TemplateId) // one row per template, even if a part was ever duplicated
            .Select(g => new VisitGroupRow(g.Key, g.Last().SupervisorId))
            .ToList();
        if (rows.Count < MinRows)
            return 0;

        var dates = VisitRecurrenceGenerator.GenerateOccurrences(last.ScheduledDate, last.ScheduledDate.AddMonths(MonthsAhead), last.RecurrenceType);
        foreach (var d in dates)
            context.VisitGroups.Add(NewOccurrence(last.BranchId, d, last.CreatedByUserId, last.RecurrenceType, recurrenceGroupId, rows));
        return dates.Count;
    }
}
