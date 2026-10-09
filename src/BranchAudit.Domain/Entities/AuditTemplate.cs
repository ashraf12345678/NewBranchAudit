using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

public class AuditTemplate : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>2026-09-27: optional English name (falls back to Name) — see Branch.NameEn.</summary>
    public string? NameEn { get; set; }

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>2026-10-02: false = audits from this template still show normally (report, PDF,
    /// lists, tickets) but are left out of every score, average, chart, KPI and branch ranking.
    /// Apply AuditRules.Scored() wherever audits are aggregated.</summary>
    public bool IncludeInScoring { get; set; } = true;

    // Navigation
    public ICollection<AuditCategory> Categories { get; set; } = new List<AuditCategory>();
    public ICollection<Audit> Audits { get; set; } = new List<Audit>();
}
