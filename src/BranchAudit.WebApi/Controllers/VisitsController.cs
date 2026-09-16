using BranchAudit.Application.Audits.Commands.SubmitAudit;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Visits (the domain calls this an Audit — one Supervisor's visit to a branch).
/// Replaces SupervisorController's visit actions and folds in QualityManagerController's
/// "view any branch's full report" action, which was a near-duplicate of the Supervisor
/// report (same Audit data, same category-score table) minus a per-question answers section
/// and an ownership check. The two stay separate actions (Report vs Details) because the two
/// roles are legitimately shown different levels of detail — this refactor removes the
/// duplicate query/controller-class plumbing, not the intentional per-role UI difference.
/// </summary>
[Authorize]
public class VisitsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly ISender _mediator;
    private readonly IFileStorageService _fileStorage;
    private readonly UserManager<ApplicationUser> _userManager;

    public VisitsController(
        IApplicationDbContext context,
        ICurrentUserService currentUser,
        ISender mediator,
        IFileStorageService fileStorage,
        UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _currentUser = currentUser;
        _mediator = mediator;
        _fileStorage = fileStorage;
        _userManager = userManager;
    }

    [HttpGet]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> SelectBranch()
    {
        var supervisorId = _currentUser.UserId!;

        var branches = await _context.SupervisorBranches
            .Where(sb => sb.SupervisorId == supervisorId)
            .Select(sb => sb.Branch)
            .OrderBy(b => b.Name)
            .ToListAsync();

        // مفيش أكتر من زيارة/تدقيق لنفس الفرع في نفس اليوم (لأي مشرف) — نفس القاعدة اللي
        // SubmitAuditCommandHandler بيفرضها، هنا بس عشان نعطّل الفرع في الفورم بدل ما نخلي
        // المشرف يملأ الاستبيان كامل ويترفض بعد كده.
        var today = DateTime.UtcNow.Date;
        var branchIds = branches.Select(b => b.Id).ToList();
        var visitedTodayBranchIds = await _context.Audits
            .Where(a => branchIds.Contains(a.BranchId) && a.VisitDate.Date == today)
            .Select(a => a.BranchId)
            .Distinct()
            .ToListAsync();

        var vm = new SelectBranchViewModel
        {
            Branches = branches,
            Templates = await _context.AuditTemplates
                .Where(t => t.IsActive)
                .OrderBy(t => t.Name)
                .ToListAsync(),
            VisitedTodayBranchIds = visitedTodayBranchIds.ToHashSet()
        };

        return View(vm);
    }

    [HttpGet]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> Create(int branchId, int templateId)
    {
        var vm = await LoadCreateAuditViewModelAsync(branchId, templateId);
        if (vm.Questions.Count == 0)
            return RedirectToAction(nameof(SelectBranch));

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> Create(int branchId, int templateId, List<AnswerInputModel> answers)
    {
        var vm = await LoadCreateAuditViewModelAsync(branchId, templateId);
        vm.Answers = answers ?? new();

        var answerDtos = new List<SubmitAuditAnswerDto>();

        foreach (var answer in vm.Answers)
        {
            var dto = new SubmitAuditAnswerDto
            {
                QuestionId = answer.QuestionId,
                IsChecked = answer.IsChecked,
                Notes = answer.Notes
            };

            if (!answer.IsChecked && answer.Photo is not null && answer.Photo.Length > 0)
            {
                await using var stream = answer.Photo.OpenReadStream();
                var url = await _fileStorage.SaveAsync(stream, answer.Photo.FileName, answer.Photo.ContentType);
                dto.PhotoUrls.Add(url);
            }

            answerDtos.Add(dto);
        }

        var command = new SubmitAuditCommand
        {
            BranchId = branchId,
            TemplateId = templateId,
            VisitDate = DateTime.UtcNow,
            Answers = answerDtos
        };

        try
        {
            var result = await _mediator.Send(command);
            return RedirectToAction(nameof(Report), new { auditId = result.AuditId });
        }
        catch (ValidationAppException ex)
        {
            vm.ErrorMessages = ex.Errors.SelectMany(e => e.Value).ToList();
            return View(vm);
        }
    }

    [HttpGet]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> History()
    {
        var supervisorId = _currentUser.UserId!;

        var visits = await _context.Audits
            .Include(a => a.Branch)
            .Where(a => a.SupervisorId == supervisorId)
            .OrderByDescending(a => a.SubmittedAt)
            .Select(a => new VisitRow
            {
                AuditId = a.Id,
                BranchName = a.Branch.Name,
                VisitDate = a.VisitDate,
                TotalScore = a.TotalScore
            })
            .ToListAsync();

        return View(new HistoryViewModel { Visits = visits });
    }

    /// <summary>A supervisor's own visit report. Keeps the old explicit route (unchanged
    /// since the Razor Pages -> MVC conversion) so existing bookmarks/links don't break.</summary>
    [HttpGet("Visits/Report/{auditId:int}")]
    [Authorize(Policy = Policies.SubmitVisits)]
    public async Task<IActionResult> Report(int auditId)
    {
        var audit = await _context.Audits
            .Include(a => a.Branch)
            .Include(a => a.CategoryScores).ThenInclude(cs => cs.Category)
            .FirstOrDefaultAsync(a => a.Id == auditId);

        if (audit is null)
            return NotFound();

        // مش سامحين مشرف يشوف تقرير زيارة مشرف تاني — ده فرق عن "نطاق الفروع" (Data Scope):
        // ملكية السجل نفسه، مش عضوية الفرع، عشان أكتر من مشرف ممكن يكونوا متابعين لنفس الفرع.
        if (audit.SupervisorId != _currentUser.UserId)
            return Forbid();

        var generatedTicketsCount = await _context.Tickets
            .CountAsync(t => t.SourceAuditAnswer != null && t.SourceAuditAnswer.AuditId == auditId);

        var vm = new AuditReportViewModel
        {
            BranchName = audit.Branch.Name,
            VisitDate = audit.VisitDate,
            TotalScore = audit.TotalScore,
            GeneratedTicketsCount = generatedTicketsCount,
            CategoryScores = audit.CategoryScores
                .Select(cs => new CategoryScoreRow { CategoryName = cs.Category.Name, Score = cs.Score })
                .ToList()
        };

        return View(vm);
    }

    /// <summary>QualityManager-facing: any branch's any visit, with full per-question answers.
    /// Was QualityManagerController.AuditReport.</summary>
    [HttpGet]
    [Authorize(Policy = Policies.ViewAnyVisit)]
    public async Task<IActionResult> Details(int auditId)
    {
        var audit = await _context.Audits
            .Include(a => a.Branch)
            .Include(a => a.CategoryScores).ThenInclude(cs => cs.Category)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question).ThenInclude(q => q.Category)
            .Include(a => a.Answers).ThenInclude(ans => ans.Attachments)
            .FirstOrDefaultAsync(a => a.Id == auditId);

        if (audit is null)
            return NotFound();

        var supervisor = await _userManager.FindByIdAsync(audit.SupervisorId);

        var generatedTicketsCount = await _context.Tickets
            .CountAsync(t => t.SourceAuditAnswer != null && t.SourceAuditAnswer.AuditId == auditId);

        var vm = new VisitDetailsViewModel
        {
            BranchName = audit.Branch.Name,
            SupervisorName = supervisor?.FullName ?? "غير معروف",
            VisitDate = audit.VisitDate,
            TotalScore = audit.TotalScore,
            GeneratedTicketsCount = generatedTicketsCount,
            CategoryScores = audit.CategoryScores
                .Select(cs => new CategoryScoreRow { CategoryName = cs.Category.Name, Score = cs.Score })
                .ToList(),
            Answers = audit.Answers
                .OrderBy(a => a.Question.Category.Order).ThenBy(a => a.Question.Order)
                .Select(a => new AuditAnswerDetailRow
                {
                    CategoryName = a.Question.Category.Name,
                    QuestionText = a.Question.Text,
                    IsChecked = a.IsChecked,
                    Notes = a.Notes,
                    PhotoUrls = a.Attachments.Select(att => att.FileUrl).ToList()
                })
                .ToList()
        };

        return View(vm);
    }

    private async Task<CreateAuditViewModel> LoadCreateAuditViewModelAsync(int branchId, int templateId)
    {
        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId);
        var template = await _context.AuditTemplates.FirstOrDefaultAsync(t => t.Id == templateId);

        var questions = await _context.AuditQuestions
            .Include(q => q.Category)
            .Where(q => q.Category.TemplateId == templateId && q.IsActive)
            .OrderBy(q => q.Category.Order).ThenBy(q => q.Order)
            .Select(q => new QuestionViewModel
            {
                Id = q.Id,
                Text = q.Text,
                CategoryName = q.Category.Name,
                RequiresPhotoOnNegative = q.RequiresPhotoOnNegative
            })
            .ToListAsync();

        return new CreateAuditViewModel
        {
            BranchId = branchId,
            TemplateId = templateId,
            BranchName = branch?.Name ?? string.Empty,
            TemplateName = template?.Name ?? string.Empty,
            Questions = questions
        };
    }
}
