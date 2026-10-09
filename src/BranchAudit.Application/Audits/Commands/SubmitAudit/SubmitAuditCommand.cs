using MediatR;

namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

/// <summary>
/// Submits a fully completed audit in one shot (no partial/draft save by design).
/// SupervisorId is taken from ICurrentUserService inside the handler, not from the client.
///
/// 2026-09-19 (Visit as the entry point of the audit process): BranchId/TemplateId are no
/// longer accepted directly from the client — an audit can only be submitted against a specific,
/// already-assigned Visit. The handler loads the Visit by VisitId and derives Branch/Template
/// from it, so a supervisor can't tamper with either by editing the posted form.
/// </summary>
public class SubmitAuditCommand : IRequest<SubmitAuditResult>
{
    public int VisitId { get; set; }

    public DateTime VisitDate { get; set; }

    public List<SubmitAuditAnswerDto> Answers { get; set; } = new();
}
