using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// An in-app notification for one user (2026-09-26) — shown under the header bell. Created by
/// the existing workflows (ticket auto-generation / manual creation / reopen, visit scheduling,
/// task assignment) through INotificationService; never edited except IsRead.
///
/// UserId is a real FK to AspNetUsers (configured in Infrastructure, no navigation property —
/// same pattern as ApplicationUser.ManagedBranchId). RelatedEntityId is deliberately NOT a FK:
/// it points at a Ticket, WorkTask or Visit depending on RelatedEntityType.
/// </summary>
public class Notification : BaseEntity
{
    public string UserId { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public NotificationEntityType RelatedEntityType { get; set; }

    public int RelatedEntityId { get; set; }

    public bool IsRead { get; set; }
}
