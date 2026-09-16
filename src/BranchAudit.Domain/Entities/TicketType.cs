using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

public class TicketType : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    // Navigation
    public ICollection<Ticket> Tickets { get; set; } = new List<Ticket>();
}
