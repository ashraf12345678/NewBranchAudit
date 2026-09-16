namespace BranchAudit.Domain.Entities;

/// <summary>
/// Denormalized per-category score for a given Audit, stored at submission
/// time purely for reporting/dashboard display. Does NOT feed into
/// Audit.TotalScore — that is calculated from all questions directly.
/// </summary>
public class AuditCategoryScore
{
    public int Id { get; set; }

    public int AuditId { get; set; }
    public Audit Audit { get; set; } = null!;

    public int CategoryId { get; set; }
    public AuditCategory Category { get; set; } = null!;

    public decimal Score { get; set; }
}
