using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Common.Services;
using BranchAudit.Application.Visits;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Lazy top-up for recurring Visit occurrences (2026-09-19 visits/scheduling rework, later
/// superseded same day by Visit becoming the audit process's entry point — this top-up mechanism
/// is unchanged by that, just operating on the renamed/repurposed Visit entity now). This app has
/// no background job/scheduler anywhere, so instead of a cron-style worker that keeps every
/// recurrence group topped up continuously, each recurring group is extended another ~3 months
/// the next time it's actually looked at — from Dashboard/SupervisorHome (the supervisor's own
/// upcoming visits) or Visits/Index (the QualityManager admin list) — whenever its furthest-out
/// generated occurrence is within 30 days.
///
/// This covers both triggers from the spec: completing the last generated occurrence in a group
/// is also handled immediately, in SubmitAuditCommandHandler (Application layer, for snappier
/// UX — the supervisor doesn't have to wait for a page reload to see their next occurrence), and
/// a date passing without ever being completed ("missed") is caught here, since nothing else
/// would ever notice that. A recurrence group nobody ever views (no supervisor login, no QM
/// visit to this page) simply won't top itself up — an accepted tradeoff given there's no
/// scheduler to trigger it any other way.
/// </summary>
public class VisitRecurrenceService : IVisitRecurrenceService
{
    private readonly IApplicationDbContext _context;

    public VisitRecurrenceService(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task TopUpRecurringVisitsAsync()
    {
        // 2026-09-19: AppClock.Today — see its own doc comment for why not DateTime.UtcNow.
        var horizon = AppClock.Today.AddDays(30);

        // 2026-10-01: cancelled rows are deliberately INCLUDED in MaxDate — a cancelled occurrence
        // keeps occupying its date, so this never regenerates it. A stopped series (any row has
        // RecurrenceEndDate, set by "cancel this and all following") is never extended again.
        var groupMaxDates = await _context.Visits
            .Where(v => v.RecurrenceGroupId != null)
            .GroupBy(v => v.RecurrenceGroupId!.Value)
            .Select(g => new { GroupId = g.Key, MaxDate = g.Max(v => v.ScheduledDate), Stopped = g.Any(v => v.RecurrenceEndDate != null) })
            .Where(g => g.MaxDate < horizon && !g.Stopped)
            .ToListAsync();

        // 2026-10-09: «زيارة مجمّعة» series — the same 30-day rule, the group recurring as a unit
        // (VisitGroupRules.ExtendSeriesAsync, shared with the submit-time top-up).
        var groupSeries = await _context.VisitGroups
            .Where(g => g.RecurrenceGroupId != null)
            .GroupBy(g => g.RecurrenceGroupId!.Value)
            .Select(g => new { SeriesId = g.Key, MaxDate = g.Max(x => x.ScheduledDate), Stopped = g.Any(x => x.RecurrenceEndDate != null) })
            .Where(g => g.MaxDate < horizon && !g.Stopped)
            .Select(g => g.SeriesId)
            .ToListAsync();
        foreach (var seriesId in groupSeries)
            await VisitGroupRules.ExtendSeriesAsync(_context, seriesId, CancellationToken.None);

        if (groupMaxDates.Count == 0)
        {
            if (groupSeries.Count > 0)
                await _context.SaveChangesAsync(CancellationToken.None);
            return;
        }

        foreach (var group in groupMaxDates)
        {
            // نجيب صف واحد من نفس المجموعة عشان ناخد منه القيم الثابتة (المشرف/الفرع/القالب/نوع
            // التكرار) اللي مبتفرقش بين صفوف نفس المجموعة — استعلام بسيط لكل مجموعة بدل محاولة
            // نلف كل حاجة في استعلام واحد معقد صعب يترجم لـ SQL.
            var sample = await _context.Visits.FirstOrDefaultAsync(v => v.RecurrenceGroupId == group.GroupId);
            if (sample is null)
                continue;

            var newDates = VisitRecurrenceGenerator.GenerateOccurrences(group.MaxDate, group.MaxDate.AddMonths(3), sample.RecurrenceType);
            foreach (var d in newDates)
            {
                _context.Visits.Add(new Visit
                {
                    SupervisorId = sample.SupervisorId,
                    BranchId = sample.BranchId,
                    TemplateId = sample.TemplateId,
                    ScheduledDate = d,
                    CreatedByUserId = sample.CreatedByUserId,
                    RecurrenceType = sample.RecurrenceType,
                    RecurrenceGroupId = group.GroupId,
                    IsCompleted = false
                });
            }
        }

        await _context.SaveChangesAsync(CancellationToken.None);
    }
}
