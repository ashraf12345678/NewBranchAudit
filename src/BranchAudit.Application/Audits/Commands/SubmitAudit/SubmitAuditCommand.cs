using MediatR;

namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

/// <summary>
/// Submits a fully completed audit in one shot (no partial/draft save by design).
/// SupervisorId is taken from ICurrentUserService inside the handler, not from the client.
/// </summary>
public class SubmitAuditCommand : IRequest<SubmitAuditResult>
{
    public int TemplateId { get; set; }

    public int BranchId { get; set; }

    public DateTime VisitDate { get; set; }

    public List<SubmitAuditAnswerDto> Answers { get; set; } = new();
}
