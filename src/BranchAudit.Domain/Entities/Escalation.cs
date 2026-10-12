using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-10 (positions plan, phase 4): one escalation step already sent — an overdue item (missed visit, overdue
/// ticket, overdue task) was escalated <see cref="Level"/> positions above its owner. Unique per
/// (EntityType, EntityId, Level), so the lazy escalation run never notifies the same step twice.
/// </summary>
public class Escalation
{
    public int Id { get; set; }

    /// <summary>Visit / Ticket / Task (stored as a string).</summary>
    public NotificationEntityType EntityType { get; set; } = NotificationEntityType.Ticket;
    public int EntityId { get; set; }

    /// <summary>1 = the owner's parent position, 2 = the one above, …</summary>
    public int Level { get; set; }

    /// <summary>The position whose holders were notified (null when nobody was found above — recorded anyway so it
    /// isn't retried on every page).</summary>
    public int? PositionId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
