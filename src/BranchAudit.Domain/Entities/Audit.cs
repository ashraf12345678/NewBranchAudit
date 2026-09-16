using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// Represents a single supervisor visit to a branch. Must be completed and
/// submitted in one session (no draft/partial save by design).
/// </summary>
public class Audit : BaseEntity
{
    public int TemplateId { get; set; }
    public AuditTemplate Template { get; set; } = null!;

    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    /// <summary>ASP.NET Identity Id of the supervisor who performed the visit.</summary>
    public string SupervisorId { get; set; } = string.Empty;

    public DateTime VisitDate { get; set; }

    public DateTime SubmittedAt { get; set; }

    /// <summary>
    /// Weighted overall score (0-100), calculated once at submission time.
    /// (sum of weights of positive answers) / (sum of all weights) * 100
    /// </summary>
    public decimal TotalScore { get; set; }

    // Navigation
    public ICollection<AuditAnswer> Answers { get; set; } = new List<AuditAnswer>();
    public ICollection<AuditCategoryScore> CategoryScores { get; set; } = new List<AuditCategoryScore>();
}
