using BranchAudit.Application.Audits.Commands.SubmitAudit;
using BranchAudit.Application.Common.Exceptions;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

[ApiController]
[Route("api/audits")]
[Authorize(Roles = "Supervisor")]
public class AuditsController : ControllerBase
{
    private readonly ISender _mediator;

    public AuditsController(ISender mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// إرسال Audit كامل مرة واحدة بعد ما المشرف يخلص كل الأسئلة في نفس الزيارة.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<SubmitAuditResult>> Submit(SubmitAuditCommand command)
    {
        try
        {
            var result = await _mediator.Send(command);
            return Ok(result);
        }
        catch (ValidationAppException ex)
        {
            return BadRequest(ex.Errors);
        }
    }
}
