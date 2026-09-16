using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Questions — categories, questions and ticket types for a selected
/// AuditTemplate. Template *creation* itself lives in TemplatesController (a separate
/// top-level resource); this controller is where a template's content is picked and edited.
/// Was QualityManagerController.Questions/CreateTicketType/CreateCategory/CreateQuestion.
/// </summary>
[Authorize(Policy = Policies.ManageTemplates)]
public class QuestionsController : Controller
{
    private readonly IApplicationDbContext _context;

    public QuestionsController(IApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int templateId)
    {
        var vm = await LoadQuestionsViewModelAsync(templateId);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTicketType(int templateId, string name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            _context.TicketTypes.Add(new TicketType { Name = name.Trim() });
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        return RedirectToAction(nameof(Index), new { templateId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCategory(int templateId, string name)
    {
        if (!string.IsNullOrWhiteSpace(name) && templateId > 0)
        {
            var order = await _context.AuditCategories.CountAsync(c => c.TemplateId == templateId);
            _context.AuditCategories.Add(new AuditCategory { TemplateId = templateId, Name = name.Trim(), Order = order });
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        return RedirectToAction(nameof(Index), new { templateId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateQuestion(
        int templateId, int categoryId, string text, decimal weight,
        bool requiresPhotoOnNegative, bool isTicketTrigger, int? defaultTicketTypeId)
    {
        var vm = await LoadQuestionsViewModelAsync(templateId);

        if (string.IsNullOrWhiteSpace(text))
        {
            vm.ErrorMessages.Add("نص السؤال مطلوب.");
            return View(nameof(Index), vm);
        }

        if (isTicketTrigger && defaultTicketTypeId is null)
        {
            vm.ErrorMessages.Add("لازم تختار نوع التذكرة لو السؤال هيفتح تذكرة تلقائي.");
            return View(nameof(Index), vm);
        }

        var order = await _context.AuditQuestions.CountAsync(q => q.CategoryId == categoryId);

        _context.AuditQuestions.Add(new AuditQuestion
        {
            CategoryId = categoryId,
            Text = text.Trim(),
            Weight = weight <= 0 ? 1 : weight,
            Order = order,
            RequiresPhotoOnNegative = requiresPhotoOnNegative,
            IsTicketTrigger = isTicketTrigger,
            DefaultTicketTypeId = isTicketTrigger ? defaultTicketTypeId : null
        });

        await _context.SaveChangesAsync(CancellationToken.None);
        return RedirectToAction(nameof(Index), new { templateId });
    }

    private async Task<QuestionsViewModel> LoadQuestionsViewModelAsync(int templateId)
    {
        var vm = new QuestionsViewModel
        {
            Templates = await _context.AuditTemplates.OrderBy(t => t.Name).ToListAsync(),
            TicketTypes = await _context.TicketTypes.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync()
        };

        vm.SelectedTemplateId = templateId > 0 ? templateId : vm.Templates.FirstOrDefault()?.Id ?? 0;

        vm.Categories = await _context.AuditCategories
            .Include(c => c.Questions).ThenInclude(q => q.DefaultTicketType)
            .Where(c => c.TemplateId == vm.SelectedTemplateId)
            .OrderBy(c => c.Order)
            .Select(c => new CategoryViewModel
            {
                Id = c.Id,
                Name = c.Name,
                Questions = c.Questions.Where(q => q.IsActive).OrderBy(q => q.Order).Select(q => new QuestionRowViewModel
                {
                    Text = q.Text,
                    Weight = q.Weight,
                    IsTicketTrigger = q.IsTicketTrigger,
                    TicketTypeName = q.DefaultTicketType != null ? q.DefaultTicketType.Name : null,
                    RequiresPhotoOnNegative = q.RequiresPhotoOnNegative
                }).ToList()
            })
            .ToListAsync();

        return vm;
    }
}
