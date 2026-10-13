using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-13: every number of the Tickets page header, KPI cards and charts. Input = the caller's ViewTickets scope
/// (TicketListQuery.Scoped) + the period / city / branch of the filter; the table-only filters never reach here.
/// Sources: open = TicketListQuery.IsOpen, overdue = TicketListQuery.IsOverdueOn (= Ticket.IsOverdue), awaiting closure =
/// ClosureQueue.AwaitingClosure, resolution time = NetworkQueries.AverageResolutionDaysAsync. Definitions agreed for the
/// numbers that had no source before (see MemoryClaude/tickets.md → "2026-10-13"):
///   • on time % = of the tickets closed in the period that have a DueDate, the share closed on or before it (business date);
///   • reopen rate = of the tickets first resolved in the period, the share with at least one Reopened log;
///   • overdue per week = tickets whose DueDate fell in that week (and has passed) and that were not closed by it;
///   • open / high-open sparklines = the state at each week end rebuilt from TicketStatusLogs — left out (null) when any
///     ticket in the set has no log, or when the rebuilt "now" does not equal the live count.
/// </summary>
public class TicketStatsService
{
    private readonly IApplicationDbContext _context;
    private readonly TicketListQuery _list;

    public TicketStatsService(IApplicationDbContext context, TicketListQuery list)
    {
        _context = context;
        _list = list;
    }

    public async Task<TicketStatsModel> BuildAsync(TicketsFilter f, TicketQueryContext ctx, TicketFilterOptions options, CancellationToken ct = default)
    {
        var today = AppClock.Today;
        var days = ExecutiveRanges.Days(f.Range!);
        var periodStart = today.AddDays(-(days - 1));
        var periodStartUtc = AppClock.StartOfDayUtc(periodStart);
        var endUtc = AppClock.StartOfDayUtc(today.AddDays(1));
        var previousStartUtc = AppClock.StartOfDayUtc(periodStart.AddDays(-days));

        var tickets = TicketListQuery.ApplyPlace(_list.Scoped(ctx), f);
        var open = tickets.Where(TicketListQuery.IsOpen);

        var vm = new TicketStatsModel
        {
            Filter = f,
            Range = f.Range!,
            RangeDays = days,
            Now = AppClock.Now,
            FirstName = (ctx.User?.FullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty,
            ShowBranches = options.ShowBranches,
            CanValidate = ctx.CanValidate,
            BranchCount = options.Branches.Count(b => (f.City is null || b.City == f.City) && (f.Branch is null || b.Id == f.Branch))
        };

        // ---- KPI cards ----
        vm.OpenNow = await open.CountAsync(ct);
        vm.HighOpen = await open.CountAsync(t => t.Severity == SeverityLevel.High, ct);
        var overdue = tickets.Where(TicketListQuery.IsOverdueOn(today));
        vm.Overdue = await overdue.CountAsync(ct);
        var oldestDue = await overdue.MinAsync(t => t.DueDate, ct);
        vm.OldestOverdueDays = oldestDue is { } od ? today.DayNumber - DateOnly.FromDateTime(od).DayNumber : null;

        var closing = _list.Scoped(ctx, ClosureQueue.AwaitingClosure(_context));
        closing = TicketListQuery.ApplyPlace(closing, f);
        vm.AwaitingClosure = await closing.CountAsync(ct);
        // GroupBy-free: the latest Resolved log per ticket, then the oldest of those in memory (no aggregate over a subquery).
        var resolvedAts = await closing
            .Select(t => t.StatusLogs.Where(l => l.Status == TicketStatus.Resolved).Max(l => (DateTime?)l.ChangedAt))
            .ToListAsync(ct);
        var oldestResolved = resolvedAts.Where(x => x.HasValue).Select(x => x!.Value).DefaultIfEmpty().Min();
        vm.OldestClosureDays = oldestResolved == default
            ? null
            : today.DayNumber - DateOnly.FromDateTime(AppClock.ToBusinessTime(oldestResolved)).DayNumber;

        vm.ReopenedNow = await tickets.CountAsync(t => t.Status == TicketStatus.Reopened, ct);
        var firstResolvedInPeriod = tickets.Where(t =>
            t.StatusLogs.Where(l => l.Status == TicketStatus.Resolved).Min(l => (DateTime?)l.ChangedAt) >= periodStartUtc
            && t.StatusLogs.Where(l => l.Status == TicketStatus.Resolved).Min(l => (DateTime?)l.ChangedAt) < endUtc);
        var resolvedCount = await firstResolvedInPeriod.CountAsync(ct);
        if (resolvedCount > 0)
        {
            var reopenedCount = await firstResolvedInPeriod.CountAsync(t => t.StatusLogs.Any(l => l.Status == TicketStatus.Reopened), ct);
            vm.ReopenRate = Math.Round(reopenedCount * 100m / resolvedCount, 0);
        }

        // ---- hero ----
        var closedInPeriod = await tickets
            .Where(t => t.ClosedAt != null && t.ClosedAt >= periodStartUtc && t.ClosedAt < endUtc)
            .Select(t => new { ClosedAt = t.ClosedAt!.Value, t.DueDate })
            .ToListAsync(ct);
        vm.ClosedInPeriod = closedInPeriod.Count;
        var withDue = closedInPeriod.Where(c => c.DueDate.HasValue).ToList();
        vm.OnTimeBase = withDue.Count;
        if (withDue.Count > 0)
        {
            var onTime = withDue.Count(c => DateOnly.FromDateTime(AppClock.ToBusinessTime(c.ClosedAt)) <= DateOnly.FromDateTime(c.DueDate!.Value));
            vm.OnTimePercent = Math.Round(onTime * 100.0 / withDue.Count, 0);
        }
        vm.AwaitingMe = (await _list.AwaitingMeIdsAsync(tickets, ctx, ct)).Count;
        vm.AvgResolutionDays = await NetworkQueries.AverageResolutionDaysForTicketsAsync(_context, periodStartUtc, endUtc, tickets, ct);
        vm.AvgResolutionDaysPrevious = await NetworkQueries.AverageResolutionDaysForTicketsAsync(_context, previousStartUtc, periodStartUtc, tickets, ct);

        // ---- weeks (oldest first; the chart puts the newest on the start side) ----
        var weekStarts = Enumerable.Range(0, TicketStatsModel.Weeks)
            .Select(k => today.AddDays(-7 * (TicketStatsModel.Weeks - k) + 1)).ToList();
        var weekStartsUtc = weekStarts.Select(AppClock.StartOfDayUtc).ToList();
        var windowFromUtc = weekStartsUtc[0];
        var windowFrom = weekStarts[0];
        var windowFromDt = windowFrom.ToDateTime(TimeOnly.MinValue);
        vm.WeekLabels = Enumerable.Range(0, TicketStatsModel.Weeks).Select(k => WeekLabel(TicketStatsModel.Weeks - 1 - k)).ToList();

        var weekRows = await tickets
            .Where(t => t.CreatedAt >= windowFromUtc || (t.ClosedAt != null && t.ClosedAt >= windowFromUtc) || (t.DueDate != null && t.DueDate >= windowFromDt))
            .Select(t => new { t.CreatedAt, t.ClosedAt, t.DueDate })
            .ToListAsync(ct);
        int WeekOfUtc(DateTime utc) => WeekIndex(weekStartsUtc, utc, endUtc);
        vm.OpenedPerWeek = Count(weekRows.Select(r => WeekOfUtc(r.CreatedAt)));
        vm.ClosedPerWeek = Count(weekRows.Where(r => r.ClosedAt.HasValue).Select(r => WeekOfUtc(r.ClosedAt!.Value)));
        vm.OverduePerWeek = Count(weekRows
            .Where(r => r.DueDate.HasValue && DateOnly.FromDateTime(r.DueDate.Value) < today
                && (!r.ClosedAt.HasValue || DateOnly.FromDateTime(AppClock.ToBusinessTime(r.ClosedAt.Value)) > DateOnly.FromDateTime(r.DueDate.Value)))
            .Select(r => WeekOfDate(weekStarts, DateOnly.FromDateTime(r.DueDate!.Value), today)));

        var reopenLogs = await _context.TicketStatusLogs
            .Where(l => l.Status == TicketStatus.Reopened && l.ChangedAt >= windowFromUtc && tickets.Any(t => t.Id == l.TicketId))
            .Select(l => l.ChangedAt)
            .ToListAsync(ct);
        vm.ReopenSpark = Count(reopenLogs.Select(WeekOfUtc));

        await LoadOpenSparksAsync(vm, tickets, weekStartsUtc, windowFromUtc, endUtc, ct);

        // ---- by status / top branches (tickets opened in the period) ----
        var inPeriod = tickets.Where(t => t.CreatedAt >= periodStartUtc && t.CreatedAt < endUtc);
        var byStatus = await inPeriod.GroupBy(t => t.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        vm.StatusSlices = TicketsFilter.TabStatuses
            .Select(s => new TicketStatusSlice { Status = s, Count = byStatus.Where(b => b.Key.ToString() == s).Sum(b => b.Count) })
            .ToList();

        if (vm.ShowBranches)
        {
            var top = await inPeriod
                .GroupBy(t => t.BranchId)
                .Select(g => new
                {
                    BranchId = g.Key,
                    Open = g.Count(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected),
                    Total = g.Count()
                })
                .OrderByDescending(x => x.Total).ThenBy(x => x.BranchId)
                .Take(6)
                .ToListAsync(ct);
            var topIds = top.Select(t => t.BranchId).ToList();
            var names = await _context.Branches.Where(b => topIds.Contains(b.Id))
                .Select(b => new { b.Id, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name })
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
            vm.TopBranches = top.Select(t => new TicketBranchBar
            {
                Name = names.GetValueOrDefault(t.BranchId) ?? "#" + t.BranchId,
                Open = t.Open,
                Closed = t.Total - t.Open
            }).ToList();
        }

        // ---- age of the open tickets ----
        var openCreated = await open.Select(t => t.CreatedAt).ToListAsync(ct);
        foreach (var created in openCreated)
        {
            var age = today.DayNumber - DateOnly.FromDateTime(AppClock.ToBusinessTime(created)).DayNumber;
            vm.AgeBuckets[age <= 3 ? 0 : age <= 7 ? 1 : age <= 14 ? 2 : 3]++;
        }

        return vm;
    }

    /// <summary>Open / high-open count at the end of each week, rebuilt from the status logs (the last log at or before
    /// each instant). Honest-only: null when a ticket has no log at all or the rebuilt "now" differs from the live count.</summary>
    private async Task LoadOpenSparksAsync(TicketStatsModel vm, IQueryable<Ticket> tickets, List<DateTime> weekStartsUtc,
        DateTime windowFromUtc, DateTime endUtc, CancellationToken ct)
    {
        var candidates = tickets.Where(t => t.CreatedAt < endUtc
            && (t.ClosedAt == null || t.ClosedAt >= windowFromUtc || (t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)));
        var ticketRows = await candidates.Select(t => new { t.Id, t.Severity }).ToListAsync(ct);
        if (ticketRows.Count == 0)
        {
            vm.OpenSpark = Enumerable.Repeat(0, TicketStatsModel.Weeks).ToList();
            vm.HighOpenSpark = Enumerable.Repeat(0, TicketStatsModel.Weeks).ToList();
            vm.OpenWeekDelta = vm.OpenNow == 0 ? 0 : null;
            vm.HighOpenWeekDelta = vm.HighOpen == 0 ? 0 : null;
            return;
        }
        var logs = await _context.TicketStatusLogs
            .Where(l => candidates.Any(t => t.Id == l.TicketId) && l.ChangedAt < endUtc)
            .Select(l => new { l.TicketId, l.Status, l.ChangedAt })
            .ToListAsync(ct);
        var byTicket = logs.GroupBy(l => l.TicketId).ToDictionary(g => g.Key, g => g.OrderBy(l => l.ChangedAt).ToList());
        if (ticketRows.Any(t => !byTicket.ContainsKey(t.Id)))
            return; // a ticket without any log — its history can't be rebuilt honestly

        // instants: the end of each week; the last one = now
        var instants = weekStartsUtc.Skip(1).Append(DateTime.UtcNow).ToList();
        var openAt = new int[instants.Count];
        var highAt = new int[instants.Count];
        foreach (var t in ticketRows)
        {
            var history = byTicket[t.Id];
            for (var i = 0; i < instants.Count; i++)
            {
                var last = history.LastOrDefault(l => l.ChangedAt <= instants[i]);
                if (last is null || last.Status is TicketStatus.Closed or TicketStatus.Rejected)
                    continue;
                openAt[i]++;
                if (t.Severity == SeverityLevel.High)
                    highAt[i]++;
            }
        }
        var n = instants.Count - 1;
        if (openAt[n] != vm.OpenNow || highAt[n] != vm.HighOpen)
            return; // the logs disagree with the live status somewhere — no sparkline rather than a wrong one
        vm.OpenSpark = openAt.ToList();
        vm.HighOpenSpark = highAt.ToList();
        vm.OpenWeekDelta = openAt[n] - openAt[n - 1];
        vm.HighOpenWeekDelta = highAt[n] - highAt[n - 1];
    }

    private static int WeekIndex(List<DateTime> startsUtc, DateTime atUtc, DateTime endUtc)
    {
        if (atUtc < startsUtc[0] || atUtc >= endUtc)
            return -1;
        for (var i = startsUtc.Count - 1; i >= 0; i--)
            if (atUtc >= startsUtc[i])
                return i;
        return -1;
    }

    private static int WeekOfDate(List<DateOnly> starts, DateOnly date, DateOnly today)
    {
        if (date < starts[0] || date > today)
            return -1;
        for (var i = starts.Count - 1; i >= 0; i--)
            if (date >= starts[i])
                return i;
        return -1;
    }

    private static List<int> Count(IEnumerable<int> weekIndexes)
    {
        var counts = new int[TicketStatsModel.Weeks];
        foreach (var i in weekIndexes)
            if (i >= 0)
                counts[i]++;
        return counts.ToList();
    }

    /// <summary>«هذا الأسبوع» / «قبل أسبوع» / «قبل أسبوعين» / «قبل N أسابيع» / «قبل N أسبوعًا».</summary>
    private static string WeekLabel(int weeksAgo) => weeksAgo switch
    {
        0 => UiText.T("هذا الأسبوع"),
        1 => UiText.T("قبل أسبوع"),
        2 => UiText.T("قبل أسبوعين"),
        <= 10 => UiText.T("قبل {0} أسابيع", weeksAgo),
        _ => UiText.T("قبل {0} أسبوعًا", weeksAgo)
    };
}
