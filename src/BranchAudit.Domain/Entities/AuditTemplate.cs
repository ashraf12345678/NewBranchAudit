using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

public class AuditTemplate : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    // Navigation
    public ICollection<AuditCategory> Categories { get; set; } = new List<AuditCategory>();
    public ICollection<Audit> Audits { get; set; } = new List<Audit>();
}
