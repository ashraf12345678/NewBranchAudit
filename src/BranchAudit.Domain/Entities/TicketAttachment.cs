using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// Evidence photo attached to a ticket — either when it's first reported (TicketsController.
/// Create, 2026-09-19) or when a Branch Manager resolves it (TicketsController.Resolve,
/// 2026-09-15 — the original and, until Purpose was added, only use of this entity). Same shape
/// as AuditAnswerAttachment, just hung off Ticket instead of AuditAnswer. A ticket can have more
/// than one of either kind (both upload forms accept multiple images).
/// </summary>
public class TicketAttachment
{
    public int Id { get; set; }

    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;

    public string FileUrl { get; set; } = string.Empty;

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Creation vs Resolution — see AttachmentPurpose. Existing rows (all predate this field)
    /// are backfilled to Resolution, since attaching a photo on ticket creation didn't exist as a
    /// code path before 2026-09-19 — see TicketAttachmentConfiguration.HasDefaultValue.
    /// </summary>
    public AttachmentPurpose Purpose { get; set; }
}
