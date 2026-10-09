using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

public class Branch : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>2026-09-27: optional English name, shown when the UI language is English (falls
    /// back to Name when empty) — see WebApi/Localization/UiLanguage.Pick.</summary>
    public string? NameEn { get; set; }

    public string? Code { get; set; }

    public string? Address { get; set; }

    public string? City { get; set; }

    public bool IsActive { get; set; } = true;

    // Navigation
    public ICollection<SupervisorBranch> SupervisorBranches { get; set; } = new List<SupervisorBranch>();
    public ICollection<Audit> Audits { get; set; } = new List<Audit>();
    public ICollection<Ticket> Tickets { get; set; } = new List<Ticket>();
}
