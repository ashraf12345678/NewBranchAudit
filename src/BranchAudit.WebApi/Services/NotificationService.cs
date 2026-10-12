using BranchAudit.WebApi.Authorization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// INotificationService implementation (2026-09-26) — see the interface for the contract. Lives in
/// WebApi (not Infrastructure) because resolving a ticket's Handler needs ITicketHandlerService.
/// Creating notifications never throws: a failure is logged and the triggering operation (which
/// has already been saved) carries on.
/// </summary>
public class NotificationService : INotificationService
{
    private const int MessageMaxLength = 500;

    private readonly IApplicationDbContext _context;
    private readonly ITicketHandlerService _ticketHandlers;
    private readonly ILogger<NotificationService> _logger;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPermissionService _permissions;

    public NotificationService(IApplicationDbContext context, ITicketHandlerService ticketHandlers, ILogger<NotificationService> logger,
        UserManager<ApplicationUser> userManager, IPermissionService permissions)
    {
        _context = context;
        _ticketHandlers = ticketHandlers;
        _logger = logger;
        _userManager = userManager;
        _permissions = permissions;
    }

    /// <summary>
    /// 2026-10-07: what a ticket notification for <c>userId</c> should point at. The MaintenanceManager has
    /// no ticket pages: it is told about the ticket's work order, or nothing when the ticket has none (it
    /// could not open it — QM/Ops see such tickets in «إنشاء أوامر العمل الناقصة»). Everyone else: the ticket.
    /// </summary>
    private async Task<Func<string, int, (NotificationEntityType Type, int Id)?>> TicketTargetsAsync(
        IReadOnlyCollection<int> ticketIds, CancellationToken cancellationToken)
    {
        // 2026-10-09 (positions plan, phase 2): "the MaintenanceManager" = whoever sees maintenance but not tickets
        // (holds ViewMaintenance, not ViewTickets) — seeded: only «مدير الصيانة». Was the role.
        var ticketViewers = (await _permissions.UsersHoldingAsync(Policies.ViewTickets, cancellationToken)).Select(u => u.Id).ToHashSet();
        var maintenanceManagers = (await _permissions.UsersHoldingAsync(Policies.ViewMaintenance, cancellationToken))
            .Where(u => !ticketViewers.Contains(u.Id))
            .Select(u => u.Id).ToHashSet();
        var workOrderByTicket = maintenanceManagers.Count == 0
            ? new Dictionary<int, int>()
            : await _context.WorkOrders.Where(w => ticketIds.Contains(w.TicketId))
                .ToDictionaryAsync(w => w.TicketId, w => w.Id, cancellationToken);
        return (userId, ticketId) => !maintenanceManagers.Contains(userId)
            ? (NotificationEntityType.Ticket, ticketId)
            : workOrderByTicket.TryGetValue(ticketId, out var workOrderId)
                ? (NotificationEntityType.WorkOrder, workOrderId)
                : null;
    }

    public async Task NotifyAsync(string userId, string message, NotificationEntityType type, int relatedEntityId, CancellationToken cancellationToken = default)
    {
        try
        {
            Add(userId, message, type, relatedEntityId);
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not create {Type} notification for entity {Id}", type, relatedEntityId);
        }
    }

    public async Task NotifyManyAsync(IReadOnlyCollection<(string UserId, string Message, int RelatedEntityId)> items, NotificationEntityType type, CancellationToken cancellationToken = default)
    {
        if (items.Count == 0) return;
        try
        {
            foreach (var (userId, message, relatedEntityId) in items)
                Add(userId, message, type, relatedEntityId);
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not create {Count} {Type} notifications", items.Count, type);
        }
    }

    public async Task NotifyPermissionHoldersAsync(string permissionKey, string message, NotificationEntityType type, int relatedEntityId, string? excludeUserId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var users = await _permissions.UsersHoldingAsync(permissionKey, cancellationToken);
            foreach (var user in users.Where(u => u.IsActive && u.Id != excludeUserId))
                Add(user.Id, message, type, relatedEntityId);
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not create {Type} notifications for holders of {Key}", type, permissionKey);
        }
    }

    public async Task NotifyTicketAssignedAsync(IEnumerable<int> ticketIds, string? excludeUserId, CancellationToken cancellationToken = default)
    {
        var ids = ticketIds.Distinct().ToList();
        if (ids.Count == 0) return;

        try
        {
            var tickets = await _context.Tickets
                .Include(t => t.Branch)
                .Include(t => t.AssignedToDepartment)
                .Where(t => ids.Contains(t.Id))
                .ToListAsync(cancellationToken);
            var targetFor = await TicketTargetsAsync(ids, cancellationToken);

            foreach (var ticket in tickets)
            {
                var message = $"تذكرة جديدة #{ticket.Id} — فرع {ticket.Branch.Name}: {Shorten(ticket.Description, 150)}";
                if (ticket.AssignedToDepartment is not null)
                    message += $" (محوّلة لقسم {ticket.AssignedToDepartment.Name})";

                foreach (var handlerId in await _ticketHandlers.GetHandlerUserIdsAsync(ticket, cancellationToken))
                {
                    if (handlerId != excludeUserId && targetFor(handlerId, ticket.Id) is { } target)
                        Add(handlerId, message, target.Type, target.Id);
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not create ticket-assigned notifications for tickets {Ids}", string.Join(",", ids));
        }
    }

    public async Task NotifyTicketReopenedAsync(int ticketId, string? reason, CancellationToken cancellationToken = default)
    {
        try
        {
            var ticket = await _context.Tickets
                .Include(t => t.Branch)
                .FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);
            if (ticket is null) return;

            // The original Handler = whoever actually submitted the resolution being rejected.
            var resolvedById = await _context.TicketStatusLogs
                .Where(l => l.TicketId == ticketId && l.Status == TicketStatus.Resolved && l.ChangedById != null)
                .OrderByDescending(l => l.ChangedAt)
                .ThenByDescending(l => l.Id)
                .Select(l => l.ChangedById)
                .FirstOrDefaultAsync(cancellationToken);

            var recipients = resolvedById is not null
                ? new List<string> { resolvedById }
                : await _ticketHandlers.GetHandlerUserIdsAsync(ticket, cancellationToken);

            var message = $"تم رفض حل التذكرة #{ticket.Id} (فرع {ticket.Branch.Name}) وإعادة فتحها";
            if (!string.IsNullOrWhiteSpace(reason))
                message += $" — السبب: {Shorten(reason, 200)}";

            var targetFor = await TicketTargetsAsync(new[] { ticket.Id }, cancellationToken);
            foreach (var userId in recipients)
            {
                if (targetFor(userId, ticket.Id) is { } target)
                    Add(userId, message, target.Type, target.Id);
            }

            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not create ticket-reopened notification for ticket {Id}", ticketId);
        }
    }

    public Task<int> GetUnreadCountAsync(string userId, CancellationToken cancellationToken = default) =>
        _context.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);

    public Task<List<Notification>> GetRecentAsync(string userId, int take, CancellationToken cancellationToken = default) =>
        _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<Notification?> MarkReadAsync(string userId, int notificationId, CancellationToken cancellationToken = default)
    {
        // Ownership is part of the lookup itself: someone else's id simply isn't found.
        var notification = await _context.Notifications
            .FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId, cancellationToken);
        if (notification is null) return null;

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
        }
        return notification;
    }

    public async Task MarkAllReadAsync(string userId, CancellationToken cancellationToken = default)
    {
        var unread = await _context.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(cancellationToken);
        if (unread.Count == 0) return;

        var now = DateTime.UtcNow;
        foreach (var n in unread)
        {
            n.IsRead = true;
            n.UpdatedAt = now;
        }
        await _context.SaveChangesAsync(cancellationToken);
    }

    private void Add(string userId, string message, NotificationEntityType type, int relatedEntityId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        _context.Notifications.Add(new Notification
        {
            UserId = userId,
            Message = Shorten(message, MessageMaxLength),
            RelatedEntityType = type,
            RelatedEntityId = relatedEntityId,
            IsRead = false,
            CreatedAt = DateTime.UtcNow
        });
    }

    private static string Shorten(string? text, int max)
    {
        var value = (text ?? string.Empty).Trim();
        return value.Length <= max ? value : value[..(max - 1)] + "…";
    }
}
