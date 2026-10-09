using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02: Employee Assessments (التقييمات) — a category of the exam question bank. Separate
/// from AuditCategory on purpose (exam questions have options and a correct answer; audit questions
/// are weighted Yes/No/Count and generate tickets). Soft delete only (IsActive = false).
/// </summary>
public class AssessmentCategory : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional English name (falls back to Name) — same convention as Branch.NameEn.</summary>
    public string? NameEn { get; set; }

    public int Order { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Optional free-text link to an AUDIT category name (matched against AuditCategory.Name). Used
    /// only for read-only "suggested branches" hints (branches whose recent scored audits are weak
    /// in that audit category) — never for scoring.
    /// </summary>
    public string? RelatedAuditCategoryName { get; set; }

    public ICollection<AssessmentQuestion> Questions { get; set; } = new List<AssessmentQuestion>();
}
