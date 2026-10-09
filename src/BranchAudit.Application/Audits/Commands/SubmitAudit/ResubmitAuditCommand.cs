namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

/// <summary>
/// 2026-10-09 — TEMPORARY «إعادة الزيارة»: the supervisor resubmits their own completed visit. Same
/// shape as <see cref="SubmitAuditCommand"/> and the SAME handler (SubmitAuditCommandHandler), which
/// overwrites the visit's audit in place (same Audit id, same AuditAnswer ids), deletes the visit's old
/// untouched auto-created tickets and creates new ones from the new answers through the normal code
/// path. Its own type (not a flag on SubmitAuditCommand) so the JSON endpoint AuditsApiController, which
/// binds SubmitAuditCommand, can't switch into this mode. Each answer's
/// <see cref="SubmitAuditAnswerDto.KeepAttachmentIds"/> lists the existing photos to keep.
/// </summary>
public class ResubmitAuditCommand : SubmitAuditCommand
{
    /// <summary>2026-10-09: true = the caller is not the visit's supervisor but passed the
    /// RevisitAnyVisit policy (QualityManager). Set ONLY by AuditsController after that check — never
    /// model-bound. The audit, tickets and work orders stay in the supervisor's name.</summary>
    public bool OnBehalfOfSupervisor { get; set; }
}
