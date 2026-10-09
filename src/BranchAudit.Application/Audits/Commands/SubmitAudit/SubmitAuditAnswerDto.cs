namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

public class SubmitAuditAnswerDto
{
    public int QuestionId { get; set; }

    public bool IsChecked { get; set; }

    /// <summary>Only meaningful when the question is Count-type — see AuditAnswer.CountValue.
    /// 2026-09-19.</summary>
    public int? CountValue { get; set; }

    public string? Notes { get; set; }

    /// <summary>2026-10-01: "تم التصحيح فورًا" — see AuditAnswer.CorrectedOnSite. The handler
    /// ignores both fields on a positive answer.</summary>
    public bool CorrectedOnSite { get; set; }
    public string? CorrectionNote { get; set; }

    /// <summary>
    /// URLs of photos already uploaded via the attachment upload endpoint
    /// (see IFileStorageService) before this final submit call.
    /// </summary>
    public List<string> PhotoUrls { get; set; } = new();

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة» only (ResubmitAuditCommand): ids of this answer's
    /// existing AuditAnswerAttachment rows to keep; every other existing photo is deleted (row + file).
    /// Ignored by a normal submit.</summary>
    public List<int> KeepAttachmentIds { get; set; } = new();
}
