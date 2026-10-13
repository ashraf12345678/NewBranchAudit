using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-13: network-wide aggregates shared by the QM home and the executive home. Moved out of
/// QualityDashboardService (LoadTopViolationsAsync / the resolution-time KPI) unchanged, plus an optional
/// branch filter (the executive home's city filter). One copy each — never re-implement them in a view or service.
/// </summary>
public static class NetworkQueries
{
    /// <summary>
    /// «أكثر المخالفات تكرارًا»: top negative answers whose audit's VisitDate is in [fromLocal, toLocalExclusive).
    /// Negative = IsChecked false (YesNo «لا», and a Count answer &gt; 0 — the submit sets IsChecked from CountValue).
    /// Scored templates only (AuditTemplate.IncludeInScoring). Counts real answers, so a group visit's parts each count.
    /// </summary>
    public static async Task<List<TopViolationRow>> TopViolationsAsync(IApplicationDbContext context, DateTime fromLocal, DateTime toLocalExclusive,
        int take, IReadOnlyCollection<int>? branchIds = null, CancellationToken ct = default)
    {
        var answers = context.AuditAnswers
            .Where(ans => !ans.IsChecked && ans.Audit.Template.IncludeInScoring
                && ans.Audit.VisitDate >= fromLocal && ans.Audit.VisitDate < toLocalExclusive);
        if (branchIds is not null)
        {
            var ids = branchIds.ToList();
            answers = answers.Where(ans => ids.Contains(ans.Audit.BranchId));
        }

        var top = await answers
            .GroupBy(ans => ans.QuestionId)
            .Select(g => new { QuestionId = g.Key, Count = g.Count(), Branches = g.Select(x => x.Audit.BranchId).Distinct().Count() })
            .OrderByDescending(x => x.Count).ThenByDescending(x => x.Branches).ThenBy(x => x.QuestionId)
            .Take(take)
            .ToListAsync(ct);
        var topIds = top.Select(t => t.QuestionId).ToList();
        var questions = await context.AuditQuestions
            .Where(q => topIds.Contains(q.Id))
            .Select(q => new
            {
                q.Id,
                Text = (UiLanguage.IsEnglish && q.TextEn != null ? q.TextEn : q.Text),
                Category = (UiLanguage.IsEnglish && q.Category.NameEn != null ? q.Category.NameEn : q.Category.Name)
            })
            .ToDictionaryAsync(q => q.Id, ct);
        return top.Select(t => new TopViolationRow
        {
            QuestionId = t.QuestionId,
            Text = questions.GetValueOrDefault(t.QuestionId)?.Text ?? string.Empty,
            CategoryName = questions.GetValueOrDefault(t.QuestionId)?.Category ?? string.Empty,
            Count = t.Count,
            BranchCount = t.Branches
        }).ToList();
    }

    /// <summary>
    /// «متوسط وقت حل التذكرة» in days (1 decimal): CreatedAt → the ticket's FIRST Resolved log, over the tickets whose
    /// first resolution falls in [fromUtc, toUtcExclusive). Null = nothing resolved in the window.
    /// </summary>
    public static Task<decimal?> AverageResolutionDaysAsync(IApplicationDbContext context, DateTime fromUtc, DateTime toUtcExclusive,
        IReadOnlyCollection<int>? branchIds = null, CancellationToken ct = default) =>
        AverageResolutionDaysAsync(FirstResolved(context, branchIds), fromUtc, toUtcExclusive, ct);

    /// <summary>2026-10-13 (Tickets page): the same average over an already-scoped ticket query — a ViewTickets scope can
    /// be a department or the creator, not only branches. Same formula; only the ticket set differs.</summary>
    public static Task<decimal?> AverageResolutionDaysForTicketsAsync(IApplicationDbContext context, DateTime fromUtc, DateTime toUtcExclusive,
        IQueryable<Ticket> tickets, CancellationToken ct = default) =>
        AverageResolutionDaysAsync(Group(context.TicketStatusLogs
            .Where(l => l.Status == TicketStatus.Resolved && tickets.Any(t => t.Id == l.TicketId))), fromUtc, toUtcExclusive, ct);

    private static async Task<decimal?> AverageResolutionDaysAsync(IQueryable<FirstResolution> firstResolved, DateTime fromUtc,
        DateTime toUtcExclusive, CancellationToken ct)
    {
        var avgHours = await firstResolved
            .Where(x => x.ResolvedAt >= fromUtc && x.ResolvedAt < toUtcExclusive)
            .Select(x => (double?)EF.Functions.DateDiffHour(x.CreatedAt, x.ResolvedAt))
            .AverageAsync(ct);
        return avgHours.HasValue ? Math.Round((decimal)avgHours.Value / 24m, 1) : null;
    }

    /// <summary>The same average per window, in one query: key = the index of the window in <paramref name="windowStartsUtc"/>
    /// (consecutive windows; the last one ends at <paramref name="lastEndUtc"/>). Windows with nothing resolved are absent.</summary>
    public static async Task<Dictionary<int, decimal>> AverageResolutionDaysPerWindowAsync(IApplicationDbContext context,
        IReadOnlyList<DateTime> windowStartsUtc, DateTime lastEndUtc, IReadOnlyCollection<int>? branchIds = null, CancellationToken ct = default)
    {
        if (windowStartsUtc.Count == 0)
            return new();
        var from = windowStartsUtc[0];
        var rows = await FirstResolved(context, branchIds)
            .Where(x => x.ResolvedAt >= from && x.ResolvedAt < lastEndUtc)
            .Select(x => new { x.ResolvedAt, Hours = EF.Functions.DateDiffHour(x.CreatedAt, x.ResolvedAt) })
            .ToListAsync(ct);
        return rows
            .GroupBy(r => WindowIndex(windowStartsUtc, r.ResolvedAt))
            .ToDictionary(g => g.Key, g => Math.Round((decimal)g.Average(r => r.Hours) / 24m, 1));
    }

    private static int WindowIndex(IReadOnlyList<DateTime> starts, DateTime at)
    {
        for (var i = starts.Count - 1; i >= 0; i--)
            if (at >= starts[i])
                return i;
        return 0;
    }

    // GroupBy على السجلات (مش subquery جوه Average) — SQL Server ما بيقبلش aggregate فوق subquery.
    private static IQueryable<FirstResolution> FirstResolved(IApplicationDbContext context, IReadOnlyCollection<int>? branchIds)
    {
        var logs = context.TicketStatusLogs.Where(l => l.Status == TicketStatus.Resolved);
        if (branchIds is not null)
        {
            var ids = branchIds.ToList();
            logs = logs.Where(l => ids.Contains(l.Ticket.BranchId));
        }
        return Group(logs);
    }

    private static IQueryable<FirstResolution> Group(IQueryable<TicketStatusLog> logs)
    {
        return logs
            .GroupBy(l => new { l.TicketId, l.Ticket.CreatedAt })
            .Select(g => new FirstResolution { CreatedAt = g.Key.CreatedAt, ResolvedAt = g.Min(l => l.ChangedAt) });
    }

    private sealed class FirstResolution
    {
        public DateTime CreatedAt { get; init; }
        public DateTime ResolvedAt { get; init; }
    }
}
