using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Templates (AuditTemplate) — a separate top-level resource from Questions:
/// creating a template is a distinct action from editing what's inside one. Was
/// QualityManagerController.CreateTemplate. No Index of its own — the template picker lives
/// on the Questions screen (QuestionsController.Index), which is where a template's content
/// is actually worked on.
/// </summary>
[Authorize(Policy = Policies.ManageTemplates)]
public class TemplatesController : Controller
{
    private readonly IApplicationDbContext _context;

    public TemplatesController(IApplicationDbContext context)
    {
        _context = context;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var template = new AuditTemplate { Name = name.Trim() };
            _context.AuditTemplates.Add(template);
            await _context.SaveChangesAsync(CancellationToken.None);
            return RedirectToAction("Index", "Questions", new { templateId = template.Id });
        }

        return RedirectToAction("Index", "Questions");
    }
}
