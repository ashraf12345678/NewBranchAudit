using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-10 (positions plan, phases 4 + 6): escalation of overdue work up the hierarchy.
///   • Items: missed visits (not done/cancelled, ScheduledDate before today, last <see cref="LookbackDays"/> days),
///     overdue tickets (DueDate before today, not Resolved/Closed/Rejected; owner = its handler) and overdue Pending
///     tasks (owner = assignee).
///   • Levels: 1 at ≥ 1 day late, 2 at ≥ 3 days, 3 at ≥ 7 days. Level n goes to the n-th step of
///     <see cref="IHierarchyResolver.ResolveUpwardAsync"/> from the owner — i.e. the holders of the n-th position above
///     whose scope COVERS the item (phase 6: of several «مدير منطقة», only the one(s) over that branch; a position with no
///     covering holder is skipped). Key: visits = ManageVisits (they open Visits/Info), tickets = ViewTickets, tasks =
///     none (the broadest branch-data scope).
///   • Each step is written once to <c>Escalations</c> (EntityType, EntityId, Level) — also when nobody is found
///     (PositionId null), so it never retries forever. Notifications are stored in Arabic.
///   • Run lazily from SidebarDataService, at most once per <see cref="Throttle"/> per app process; never breaks a page.
/// </summary>
public interface IEscalationService
{
    Task RunIfDueAsync(CancellationToken ct = default);
}

public class EscalationService : IEscalationService
{
    public static readonly int[] LevelDays = { 1, 3, 7 };
    public const int LookbackDays = 60;
    public static readonly TimeSpan Throttle = TimeSpan.FromMinutes(10);
    private const int MaxItemsPerRun = 500;

    private static long _lastRunTicks;

    private readonly IApplicationDbContext _context;
    private readonly IHierarchyResolver _hierarchy;
    private readonly ITicketHandlerService _ticketHandlers;
    private readonly INotificationService _notifications;
    private readonly ILogger<EscalationService> _logger;

    public EscalationService(IApplicationDbContext context, IHierarchyResolver hierarchy, ITicketHandlerService ticketHandlers,
        INotificationService notifications, ILogger<EscalationService> logger)
    {
        _context = context;
        _hierarchy = hierarchy;
        _ticketHandlers = ticketHandlers;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task RunIfDueAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow.Ticks;
        var last = Interlocked.Read(ref _lastRunTicks);
        if (now - last < Throttle.Ticks || Interlocked.CompareExchange(ref _lastRunTicks, now, last) != last)
            return;

        try { await RunAsync(ct); }
        catch (Exception ex) { _logger.LogError(ex, "Escalation run failed"); }
    }

    private sealed record Candidate(NotificationEntityType Type, int Id, OrgItem Item, string OwnerId, int DaysLate, string? Key, string Label);

    public async Task RunAsync(CancellationToken ct = default)
    {
        var today = AppClock.Today;
        var from = today.AddDays(-LookbackDays);
        var candidates = new List<Candidate>();

        var visits = await _context.Visits.AsNoTracking()
            .Where(v => !v.IsCompleted && v.CancelledAt == null && v.ScheduledDate < today && v.ScheduledDate >= from)
            .Select(v => new { v.Id, v.BranchId, v.SupervisorId, v.ScheduledDate, Branch = v.Branch.Name })
            .Take(MaxItemsPerRun).ToListAsync(ct);
        candidates.AddRange(visits.Select(v => new Candidate(NotificationEntityType.VisitInfo, v.Id,
            new OrgItem(v.BranchId, null, v.SupervisorId), v.SupervisorId, today.DayNumber - v.ScheduledDate.DayNumber,
            PermissionCatalog.ManageVisits, $"زيارة فرع {v.Branch} بتاريخ {v.ScheduledDate:yyyy/MM/dd} لم تتم")));

        var todayStart = today.ToDateTime(TimeOnly.MinValue);
        var tickets = await _context.Tickets
            .Where(t => t.DueDate != null && t.DueDate < todayStart && t.DueDate >= from.ToDateTime(TimeOnly.MinValue)
                        && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .Take(MaxItemsPerRun).ToListAsync(ct);
        foreach (var t in tickets)
        {
            var owner = (await _ticketHandlers.GetHandlerUserIdsAsync(t, ct)).FirstOrDefault();
            if (owner is null)
                continue;
            candidates.Add(new Candidate(NotificationEntityType.Ticket, t.Id, new OrgItem(t.BranchId, t.AssignedToDepartmentId, owner), owner,
                today.DayNumber - DateOnly.FromDateTime(t.DueDate!.Value).DayNumber, PermissionCatalog.ViewTickets,
                $"التذكرة #{t.Id} متأخرة عن موعدها"));
        }

        var tasks = await _context.WorkTasks.AsNoTracking()
            .Where(t => t.Status != WorkTaskStatus.Done && !t.IsArchived && t.DueDate != null && t.DueDate < today && t.DueDate >= from)
            .Select(t => new { t.Id, t.BranchId, t.AssignedToUserId, t.DueDate, t.Title })
            .Take(MaxItemsPerRun).ToListAsync(ct);
        candidates.AddRange(tasks.Select(t => new Candidate(NotificationEntityType.Task, t.Id,
            new OrgItem(t.BranchId, null, t.AssignedToUserId), t.AssignedToUserId, today.DayNumber - t.DueDate!.Value.DayNumber,
            null, $"المهمة «{t.Title}» متأخرة عن موعدها")));

        if (candidates.Count == 0)
            return;

        var done = (await _context.Escalations.AsNoTracking()
                .Where(e => e.CreatedAt >= from.ToDateTime(TimeOnly.MinValue).AddDays(-1))
                .Select(e => new { e.EntityType, e.EntityId, e.Level }).ToListAsync(ct))
            .Select(e => (e.EntityType, e.EntityId, e.Level)).ToHashSet();

        var notifications = new Dictionary<NotificationEntityType, List<(string UserId, string Message, int RelatedEntityId)>>();
        foreach (var c in candidates)
        {
            var dueLevels = Enumerable.Range(1, LevelDays.Length)
                .Where(level => c.DaysLate >= LevelDays[level - 1] && !done.Contains((c.Type, c.Id, level))).ToList();
            if (dueLevels.Count == 0)
                continue;

            var steps = await _hierarchy.ResolveUpwardAsync(c.Item, c.OwnerId, c.Key);
            foreach (var level in dueLevels)
            {
                var step = steps.Count >= level ? steps[level - 1] : null;
                _context.Escalations.Add(new Escalation
                {
                    EntityType = c.Type, EntityId = c.Id, Level = level, PositionId = step?.PositionId, CreatedAt = DateTime.UtcNow
                });
                if (step is null)
                    continue;
                var message = $"تصعيد (مستوى {level}): {c.Label} — متأخر {c.DaysLate} يوم.";
                if (!notifications.TryGetValue(c.Type, out var list))
                    notifications[c.Type] = list = new();
                list.AddRange(step.Holders.Where(h => h.Id != c.OwnerId).Select(h => (h.Id, message, c.Id)));
            }
        }

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Another process wrote the same step first (unique EntityType + EntityId + Level) — skip this round.
            _logger.LogWarning(ex, "Escalation rows already written by another run");
            return;
        }

        foreach (var (type, items) in notifications)
            if (items.Count > 0)
                await _notifications.NotifyManyAsync(items, type, ct);
    }
}
