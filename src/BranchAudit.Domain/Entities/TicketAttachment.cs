namespace BranchAudit.Domain.Entities;

/// <summary>
/// Evidence photo attached when a Branch Manager closes a ticket (2026-09-15) — same shape as
/// AuditAnswerAttachment, just hung off Ticket instead of AuditAnswer. A ticket can have more
/// than one (the Close popup accepts multiple images).
/// </summary>
public class TicketAttachment
{
    public int Id { get; set; }

    public int TicketId { get; set; }
    public Ticket Ticket { get; set; } = null!;

    public string FileUrl { get; set; } = string.Empty;

    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}
