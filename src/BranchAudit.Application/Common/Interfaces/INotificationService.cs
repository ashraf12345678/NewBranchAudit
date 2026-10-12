using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Common.Interfaces;

/// <summary>
/// In-app notifications (2026-09-26). Declared here so Application-layer code
/// (SubmitAuditCommandHandler) can notify without knowing about Identity users; implemented in
/// WebApi (NotificationService), which can resolve who a ticket's Handler is.
///
/// Every read/update method takes the user id explicitly and is scoped to it — callers pass the
/// *current* user's id, so no method can read or change someone else's notifications.
/// Notification failures are logged and swallowed by the implementation: a notification must
/// never break the business operation that triggered it.
/// </summary>
public interface INotificationService
{
    Task NotifyAsync(string userId, string message, NotificationEntityType type, int relatedEntityId, CancellationToken cancellationToken = default);

    /// <summary>2026-10-02: several notifications of one type in a single save (e.g. one per assigned
    /// exam). Same rules as NotifyAsync: never throws.</summary>
    Task NotifyManyAsync(IReadOnlyCollection<(string UserId, string Message, int RelatedEntityId)> items, NotificationEntityType type, CancellationToken cancellationToken = default);

    /// <summary>2026-10-09: the same notification to every user whose position holds <paramref name="permissionKey"/>
    /// (a Domain.Permissions.PermissionCatalog key — positions plan phase 2; was "every user in a role") (e.g. every
    /// QualityManager when a «زيارة مجمّعة» result is stored), except <paramref name="excludeUserId"/>.
    /// Same rules as NotifyAsync: never throws.</summary>
    Task NotifyPermissionHoldersAsync(string permissionKey, string message, NotificationEntityType type, int relatedEntityId, string? excludeUserId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Notifies the current Handler(s) of each ticket that it was assigned/routed to them — the
    /// department's manager when the ticket is routed to a department, otherwise the branch's
    /// BranchManager (same rule as TicketsController.CanResolveTicket). <paramref name="excludeUserId"/>
    /// (typically whoever created the ticket) is never notified about their own action.
    /// </summary>
    Task NotifyTicketAssignedAsync(IEnumerable<int> ticketIds, string? excludeUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Notifies the ticket's original Handler that QualityManager reopened it: the user who
    /// submitted the resolution (latest TicketStatusLog with Status = Resolved). Falls back to the
    /// ticket's current Handler(s) only if no such log entry exists.
    /// </summary>
    Task NotifyTicketReopenedAsync(int ticketId, string? reason, CancellationToken cancellationToken = default);

    Task<int> GetUnreadCountAsync(string userId, CancellationToken cancellationToken = default);

    /// <summary>The user's newest notifications, newest first.</summary>
    Task<List<Notification>> GetRecentAsync(string userId, int take, CancellationToken cancellationToken = default);

    /// <summary>Marks one notification read — only if it belongs to <paramref name="userId"/>. Returns it, or null when it
    /// doesn't exist or belongs to someone else (callers treat both the same: not found).</summary>
    Task<Notification?> MarkReadAsync(string userId, int notificationId, CancellationToken cancellationToken = default);

    Task MarkAllReadAsync(string userId, CancellationToken cancellationToken = default);
}
