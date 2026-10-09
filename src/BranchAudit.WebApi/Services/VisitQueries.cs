using System.Linq.Expressions;
using BranchAudit.Application.Visits;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore.Query;

namespace BranchAudit.WebApi.Services;

/// <summary>2026-10-01: the computed status of a (not cancelled) visit. Not stored.</summary>
public enum VisitStatus
{
    Completed,
    Today,
    Upcoming,
    Missed
}

/// <summary>
/// The app's single definition of an "upcoming" visit for a supervisor (2026-09-26 — extracted from
/// DashboardController.SupervisorHome / VisitsController's per-supervisor "next visit", which had it
/// inline, so "مهامي" uses exactly the same rule): assigned to the supervisor, not completed yet,
/// not cancelled, and scheduled today or later (business-local date — pass AppClock.Today).
///
/// 2026-10-01: also the single definition of <see cref="VisitStatus"/> — <see cref="StatusRule"/>
/// is written once and used three ways: translated to SQL (<see cref="StatusExpression"/> for
/// GroupBy counts, <see cref="WithStatus"/> for filtering) and compiled (<see cref="StatusOf"/>)
/// for rows already in memory. Cancelled visits have no status: exclude them first
/// (<see cref="VisitRules.NotCancelled"/>).
/// </summary>
public static class VisitQueries
{
    public static IQueryable<Visit> UpcomingFor(this IQueryable<Visit> visits, string supervisorId, DateOnly today) =>
        visits.NotCancelled().Where(v => v.SupervisorId == supervisorId && !v.IsCompleted && v.ScheduledDate >= today);

    /// <summary>2026-10-02: the same "upcoming" rule for a branch (any supervisor) — the branch
    /// profile's «الزيارة القادمة» is the earliest of these.</summary>
    public static IQueryable<Visit> UpcomingForBranch(this IQueryable<Visit> visits, int branchId, DateOnly today) =>
        visits.NotCancelled().Where(v => v.BranchId == branchId && !v.IsCompleted && v.ScheduledDate >= today);

    // (isCompleted, scheduledDate, today) → status. THE rule.
    private static readonly Expression<Func<bool, DateOnly, DateOnly, VisitStatus>> StatusRule =
        (isCompleted, date, today) => isCompleted ? VisitStatus.Completed
            : date == today ? VisitStatus.Today
            : date > today ? VisitStatus.Upcoming
            : VisitStatus.Missed;

    private static readonly Func<bool, DateOnly, DateOnly, VisitStatus> CompiledRule = StatusRule.Compile();

    public static VisitStatus StatusOf(bool isCompleted, DateOnly scheduledDate, DateOnly today) =>
        CompiledRule(isCompleted, scheduledDate, today);

    /// <summary><see cref="StatusRule"/> as a Visit → status expression EF can translate (a SQL CASE);
    /// "today" stays a SQL parameter.</summary>
    public static Expression<Func<Visit, VisitStatus>> StatusExpression(DateOnly today)
    {
        var v = Expression.Parameter(typeof(Visit), "v");
        var todayValue = Expression.Property(Expression.Constant(new TodayHolder(today)), nameof(TodayHolder.Today));
        var body = new ReplacingExpressionVisitor(
                StatusRule.Parameters.ToArray(),
                new Expression[] { Expression.Property(v, nameof(Visit.IsCompleted)), Expression.Property(v, nameof(Visit.ScheduledDate)), todayValue })
            .Visit(StatusRule.Body);
        return Expression.Lambda<Func<Visit, VisitStatus>>(body, v);
    }

    public static IQueryable<Visit> WithStatus(this IQueryable<Visit> visits, VisitStatus status, DateOnly today)
    {
        var expr = StatusExpression(today);
        var predicate = Expression.Lambda<Func<Visit, bool>>(
            Expression.Equal(expr.Body, Expression.Constant(status)), expr.Parameters);
        return visits.Where(predicate);
    }

    // ---- 2026-10-09: «زيارة مجمّعة» on the admin Visits page — one entry per group ----
    // The entry is the group's lead part (lowest-id part not cancelled); its status is the GROUP's, through
    // the same StatusRule: "completed" = the group is closed, "date" = the earliest date of a part still
    // open (so a part moved by «تأجيل الجزء الناقص» counts with its new date), else the group's date.
    // A past date with an open part = Missed = «ناقصة».

    private static readonly Expression<Func<Visit, bool>> EntryIsCompleted =
        v => v.VisitGroupId == null ? v.IsCompleted : v.VisitGroup!.Status != VisitGroupStatus.InProgress;

    private static readonly Expression<Func<Visit, DateOnly>> EntryStatusDate =
        v => v.VisitGroupId == null
            ? v.ScheduledDate
            : v.VisitGroup!.Parts.Where(p => p.CancelledAt == null && !p.IsCompleted).Min(p => (DateOnly?)p.ScheduledDate) ?? v.VisitGroup.ScheduledDate;

    /// <summary>Only one row per group (its lead part) + every single visit. Apply after NotCancelled.</summary>
    public static IQueryable<Visit> OneEntryPerGroup(this IQueryable<Visit> visits) =>
        visits.Where(v => v.VisitGroupId == null || v.Id == v.VisitGroup!.Parts.Where(p => p.CancelledAt == null).Min(p => p.Id));

    /// <summary><see cref="StatusExpression"/> for list entries (single visit or a group's lead part).</summary>
    public static Expression<Func<Visit, VisitStatus>> EntryStatusExpression(DateOnly today)
    {
        var v = Expression.Parameter(typeof(Visit), "v");
        var todayValue = Expression.Property(Expression.Constant(new TodayHolder(today)), nameof(TodayHolder.Today));
        var body = new ReplacingExpressionVisitor(
                StatusRule.Parameters.ToArray(),
                new[]
                {
                    new ReplacingExpressionVisitor(EntryIsCompleted.Parameters.ToArray(), new Expression[] { v }).Visit(EntryIsCompleted.Body),
                    new ReplacingExpressionVisitor(EntryStatusDate.Parameters.ToArray(), new Expression[] { v }).Visit(EntryStatusDate.Body),
                    todayValue
                })
            .Visit(StatusRule.Body);
        return Expression.Lambda<Func<Visit, VisitStatus>>(body, v);
    }

    public static IQueryable<Visit> WithEntryStatus(this IQueryable<Visit> visits, VisitStatus status, DateOnly today)
    {
        var expr = EntryStatusExpression(today);
        var predicate = Expression.Lambda<Func<Visit, bool>>(
            Expression.Equal(expr.Body, Expression.Constant(status)), expr.Parameters);
        return visits.Where(predicate);
    }

    private sealed record TodayHolder(DateOnly Today);
}
