using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Templates (AuditTemplate). 2026-09-19: gained Index/Edit/Update/Delete. A template's
/// *contents* (categories/questions) are still edited on Questions/Index — a question belongs to
/// exactly one category, which belongs to exactly one template, so "which questions are in this
/// template" is already answered by creating a question (add) or soft-deleting it (remove) there;
/// this controller only manages the template itself (name/description/soft delete).
/// </summary>
[Authorize(Policy = Policies.ManageTemplates)]
public class TemplatesController : Controller
{
    private readonly IApplicationDbContext _context;

    public TemplatesController(IApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var listedCategories = _context.AuditCategories.NotRetired(); // inlined by EF inside the projection
        var vm = new TemplatesIndexViewModel
        {
            Templates = await _context.AuditTemplates
                .Where(t => t.IsActive)
                .OrderBy(t => t.Name)
                .Select(t => new TemplateListRow
                {
                    Id = t.Id,
                    Name = t.Name,
                    NameEn = t.NameEn,
                    Description = t.Description,
                    CategoriesCount = listedCategories.Count(c => c.TemplateId == t.Id),
                    ActiveQuestionsCount = t.Categories.SelectMany(c => c.Questions).Count(q => q.IsActive),
                    AuditsCount = t.Audits.Count,
                    IncludeInScoring = t.IncludeInScoring
                })
                .ToListAsync()
        };
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string? nameEn, bool includeInScoring = true)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var template = new AuditTemplate
            {
                Name = name.Trim(),
                NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(),
                IncludeInScoring = includeInScoring
            };
            _context.AuditTemplates.Add(template);
            await _context.SaveChangesAsync(CancellationToken.None);
            return RedirectToAction("Index", "Questions", new { templateId = template.Id });
        }

        return RedirectToAction("Index", "Questions");
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var template = await _context.AuditTemplates.FirstOrDefaultAsync(t => t.Id == id && t.IsActive);
        if (template is null)
            return NotFound();

        return View(new TemplateEditViewModel { TemplateId = template.Id, Name = template.Name, NameEn = template.NameEn, Description = template.Description, IncludeInScoring = template.IncludeInScoring });
    }

    /// <summary>Rename/describe only. Editing the questions inside doesn't touch past audits:
    /// AuditAnswer rows point at concrete AuditQuestion rows, which are only ever soft-deleted.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, string name, string? nameEn, string? description, bool includeInScoring)
    {
        var template = await _context.AuditTemplates.FirstOrDefaultAsync(t => t.Id == id && t.IsActive);
        if (template is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(name))
        {
            var vm = new TemplateEditViewModel { TemplateId = id, Name = template.Name, NameEn = template.NameEn, Description = template.Description, IncludeInScoring = includeInScoring };
            vm.ErrorMessages.Add(UiText.T("اسم القالب مطلوب."));
            return View(nameof(Edit), vm);
        }

        template.Name = name.Trim();
        template.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        template.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        template.IncludeInScoring = includeInScoring; // بيأثر فورًا على كل السكورات (قديمة وجديدة) — مفيش حاجة متخزنة تتعاد
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم تعديل القالب.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Confirmation page — always shown (not only when pending visits exist) so the
    /// warning and the count can't be skipped by a direct POST link.</summary>
    [HttpGet]
    public async Task<IActionResult> Delete(int id)
    {
        var vm = await LoadDeleteViewModelAsync(id);
        return vm is null ? NotFound() : View(vm);
    }

    /// <summary>2026-09-19: soft delete (IsActive = false), same pattern as
    /// QuestionsController.DeleteQuestion. Pending visits (AuditId == null) on this template are
    /// NOT changed or cancelled: they keep working (AuditsController.Create/SubmitAuditCommandHandler
    /// load questions by visit.TemplateId without an IsActive check on the template), the
    /// confirmation page just tells the admin how many there are.</summary>
    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var template = await _context.AuditTemplates.FirstOrDefaultAsync(t => t.Id == id && t.IsActive);
        if (template is null)
            return NotFound();

        template.IsActive = false;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حذف القالب.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<TemplateDeleteViewModel?> LoadDeleteViewModelAsync(int id)
    {
        var template = await _context.AuditTemplates.FirstOrDefaultAsync(t => t.Id == id && t.IsActive);
        if (template is null)
            return null;

        return new TemplateDeleteViewModel
        {
            TemplateId = id,
            Name = UiLanguage.Pick(template.Name, template.NameEn),
            AuditsCount = await _context.Audits.CountAsync(a => a.TemplateId == id),
            PendingVisitsCount = await _context.Visits.NotCancelled().CountAsync(v => v.TemplateId == id && v.AuditId == null && !v.IsCompleted)
        };
    }
}
