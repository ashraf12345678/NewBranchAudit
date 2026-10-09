using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

public class AuditAnswer : BaseEntity
{
    public int AuditId { get; set; }
    public Audit Audit { get; set; } = null!;

    public int QuestionId { get; set; }
    public AuditQuestion Question { get; set; } = null!;

    /// <summary>true = positive/no issue, false = negative/issue found. For a YesNo question
    /// this is literally Yes/No. For a Count question (2026-09-19) it's derived — true when
    /// CountValue == 0, false when CountValue &gt; 0 — kept so every downstream consumer that
    /// already keys off "negative" (OccurrenceCount, IsTicketTrigger, RequiresPhotoOnNegative)
    /// keeps working unchanged for both question types.</summary>
    public bool IsChecked { get; set; }

    public string? Notes { get; set; }

    /// <summary>Only set when the question is Count-type (Question.QuestionType == Count) — the
    /// number the supervisor entered. Null for a YesNo answer. 2026-09-19.</summary>
    public int? CountValue { get; set; }

    /// <summary>2026-10-09: points this Count answer deducted, stored at submit time
    /// (CountQuestionScoring). The report shows this stored value instead of recalculating it. Null
    /// for a YesNo answer, and for Count answers submitted before 2026-10-09 — those were scored with
    /// the old rule (CountQuestionScoring.CalculateLegacy) and are never recalculated.</summary>
    public decimal? CountDeduction { get; set; }

    /// <summary>
    /// Auto-calculated at submission time for negative answers only:
    /// how many times this question has been answered negatively for this
    /// branch across all previous submitted audits (including this one).
    /// Null for positive answers.
    /// </summary>
    public int? OccurrenceCount { get; set; }

    /// <summary>2026-10-01: the supervisor fixed this negative item on the spot ("تم التصحيح
    /// فورًا" on the audit form). Only ever true on a negative answer. When true no ticket is
    /// generated, even for an IsTicketTrigger question — the score deduction, OccurrenceCount,
    /// severity and photo rules are unchanged.</summary>
    public bool CorrectedOnSite { get; set; }

    /// <summary>2026-10-01: what the supervisor did to fix it (optional, max 500). Only kept when
    /// CorrectedOnSite is true.</summary>
    public string? CorrectionNote { get; set; }

    /// <summary>Set if this negative answer auto-generated a ticket.</summary>
    public int? GeneratedTicketId { get; set; }
    public Ticket? GeneratedTicket { get; set; }

    // Navigation
    public ICollection<AuditAnswerAttachment> Attachments { get; set; } = new List<AuditAnswerAttachment>();
}
