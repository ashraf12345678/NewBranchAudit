using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02: one exam question in the bank. v2 (same day): a question is an optional STEM (scenario
/// text, optional image) + one or more PARTS (AssessmentQuestionPart), each with its own type, points,
/// answer key and red-line flag — a plain MCQ is one part without a label, a case is parts أ/ب/ج.
/// Attempts never read this row for grading/results — they snapshot it (with its parts, options and
/// rubric) when the attempt starts, so editing or deactivating a question never changes an old result.
/// Soft delete only (IsActive).
/// </summary>
public class AssessmentQuestion : BaseEntity
{
    public int CategoryId { get; set; }
    public AssessmentCategory Category { get; set; } = null!;

    /// <summary>The question text / shared scenario of all parts (v1 column "Text").</summary>
    public string Stem { get; set; } = string.Empty;
    public string? StemEn { get; set; }

    /// <summary>Optional image, stored through IFileStorageService.</summary>
    public string? ImagePath { get; set; }

    /// <summary>Shown after submit when the exam allows it (ShowAnswersAfterSubmit).</summary>
    public string? Explanation { get; set; }
    public string? ExplanationEn { get; set; }

    /// <summary>«مفاهيم / حسابي / موقف ميداني» — information only.</summary>
    public AssessmentSkillType SkillType { get; set; } = AssessmentSkillType.Concept;

    /// <summary>
    /// SUM of the parts' points. Stored (so exam maxima and random-rule draws are plain SQL) and kept
    /// in sync in ONE place: AssessmentQuestionsController.Save, which rewrites the parts as a set.
    /// </summary>
    public decimal Points { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Human-readable number derived from the PK — "A201". Not a column (get-only). Deliberately a
    /// different prefix from audit questions' "Q001" (AuditQuestion.Reference) so the two never collide.
    /// </summary>
    public string Reference => FormatReference(Id);

    public static string FormatReference(int id) => $"A{id:000}";

    public ICollection<AssessmentQuestionPart> Parts { get; set; } = new List<AssessmentQuestionPart>();
}
