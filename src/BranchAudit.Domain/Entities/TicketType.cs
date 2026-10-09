using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

public class TicketType : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>2026-09-27: optional English name (falls back to Name) — see Branch.NameEn.</summary>
    public string? NameEn { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 2026-10-08: «نوع صيانة» — at most one type (filtered unique index). A ticket of this type is routed
    /// to the department flagged Department.IsMaintenance: pre-selected on Tickets/Create (the user may
    /// change it) and set at creation for audit-generated tickets (SubmitAuditCommandHandler). Set on the
    /// TicketTypes screen; never looked up by name.
    /// </summary>
    public bool IsMaintenance { get; set; }

    // Navigation
    public ICollection<Ticket> Tickets { get; set; } = new List<Ticket>();
}
