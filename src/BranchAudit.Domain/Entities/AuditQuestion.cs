using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

public class AuditQuestion : BaseEntity
{
    public int CategoryId { get; set; }
    public AuditCategory Category { get; set; } = null!;

    public string Text { get; set; } = string.Empty;

    /// <summary>2026-09-27: optional English text (falls back to Text) — see Branch.NameEn.</summary>
    public string? TextEn { get; set; }

    /// <summary>
    /// 2026-09-21: human-readable question number ("Q001"), derived from the primary key — not a
    /// stored column (no migration; get-only, so EF doesn't map it). Derived on purpose: it is
    /// unique, never renumbers when questions are reordered/deleted, and so old audit reports
    /// keep pointing at the same "Q004" forever. It is global across templates, not per-template.
    /// </summary>
    public string Reference => FormatReference(Id);

    public static string FormatReference(int id) => $"Q{id:000}";

    public int Order { get; set; }

    /// <summary>
    /// Relative importance of this question. Used to calculate the weighted
    /// TotalScore of an Audit: (sum of weights of positive answers) / (sum of all weights) * 100
    /// A Count question doesn't participate in this ratio at all. Since 2026-10-09 its Weight is
    /// what a count of exactly 1 deducts (CountQuestionScoring) — before that it was ignored.
    /// </summary>
    public decimal Weight { get; set; } = 1;

    /// <summary>2026-09-19. YesNo is the original/default type — every question created before
    /// this field existed is YesNo. See QuestionType's own doc comment for how Count differs.</summary>
    public QuestionType QuestionType { get; set; } = QuestionType.YesNo;

    /// <summary>Only used when QuestionType == Count: points deducted from the audit (and that
    /// question's category) score per unit counted. Null for a YesNo question.</summary>
    public decimal? PointsPerUnit { get; set; }

    /// <summary>Only used when QuestionType == Count: the cap on how much this single question
    /// can deduct, no matter how high the count goes. Rule (2026-10-09, CountQuestionScoring):
    /// 0 → 0, 1 → Weight, ≥ 2 → min(count * PointsPerUnit, MaxDeduction). Null for a YesNo question.</summary>
    public decimal? MaxDeduction { get; set; }

    /// <summary>
    /// If true, a negative answer automatically generates a Ticket. "Negative" means
    /// IsChecked = false for a YesNo question, or CountValue &gt; 0 for a Count question
    /// (2026-09-19) — see SubmitAuditCommandHandler.
    /// </summary>
    public bool IsTicketTrigger { get; set; }

    /// <summary>
    /// 2026-10-10: the alternative to IsTicketTrigger (never both) — a negative answer creates a
    /// WorkTask («مهمة») for the visited branch's manager(s) instead of a ticket. Same exception as
    /// tickets: an answer marked CorrectedOnSite creates nothing. See SubmitAuditCommandHandler.
    /// </summary>
    public bool IsTaskTrigger { get; set; }

    public int? DefaultTicketTypeId { get; set; }
    public TicketType? DefaultTicketType { get; set; }

    /// <summary>
    /// Starting severity suggested for the auto-generated ticket.
    /// May be overridden at runtime based on OccurrenceCount.
    /// </summary>
    public SeverityLevel? DefaultSeverity { get; set; }

    /// <summary>
    /// If true, the supervisor must attach a photo on a negative answer to this question — "No"
    /// for YesNo, or a count &gt; 0 for Count (2026-09-19).
    /// </summary>
    public bool RequiresPhotoOnNegative { get; set; }

    public bool IsActive { get; set; } = true;

    // Navigation
    public ICollection<AuditAnswer> Answers { get; set; } = new List<AuditAnswer>();
}
