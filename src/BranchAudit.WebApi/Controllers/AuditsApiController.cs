using BranchAudit.Application.Audits.Commands.SubmitAudit;
using BranchAudit.Application.Common.Exceptions;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Renamed from AuditsController 2026-09-19 — freed the "AuditsController" name for the
/// MVC controller that used to be VisitsController (the actual UI flow for submitting an
/// audit), which fits that name more naturally since it's exactly the domain's Audit entity.
/// This controller's own route is explicit ([Route("api/audits")]), so the rename doesn't
/// change the URL at all — still unused by the current UI (VisitsController/now
/// AuditsController's Create action calls MediatR directly), kept in case a future SPA/mobile
/// client needs a JSON endpoint.
/// </summary>
[ApiController]
[Route("api/audits")]
[Authorize(Policy = BranchAudit.WebApi.Authorization.Policies.SubmitVisits)] // 2026-10-09: was Roles = "Supervisor"
public class AuditsApiController : ControllerBase
{
    private readonly ISender _mediator;

    public AuditsApiController(ISender mediator)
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
