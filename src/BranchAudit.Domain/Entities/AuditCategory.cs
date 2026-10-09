using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// Grouping of questions for display/reporting purposes only.
/// Category has no weight of its own — the overall Audit score is calculated
/// directly from all questions' weights regardless of category.
/// </summary>
public class AuditCategory : BaseEntity
{
    public int TemplateId { get; set; }
    public AuditTemplate Template { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    /// <summary>2026-09-27: optional English name (falls back to Name) — see Branch.NameEn.</summary>
    public string? NameEn { get; set; }

    public int Order { get; set; }

    // Navigation
    public ICollection<AuditQuestion> Questions { get; set; } = new List<AuditQuestion>();
}
