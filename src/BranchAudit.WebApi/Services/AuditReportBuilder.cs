using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// One audit's report data (AuditReportViewModel) — the on-screen report, its PDF and, since 2026-10-09,
/// each part section of the «زيارة مجمّعة» combined PDF. Moved out of AuditsController unchanged on
/// 2026-10-09 (LoadAuditForReportAsync + BuildReportAsync) so VisitGroupsController builds the parts exactly
/// the same way.
/// </summary>
public class AuditReportBuilder
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public AuditReportBuilder(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    public Task<Audit?> LoadAuditForReportAsync(int auditId) =>
        _context.Audits
            .Include(a => a.Branch)
            .Include(a => a.CategoryScores).ThenInclude(cs => cs.Category)
            .Include(a => a.Answers).ThenInclude(ans => ans.Question).ThenInclude(q => q.Category)
            .Include(a => a.Answers).ThenInclude(ans => ans.Attachments)
            .FirstOrDefaultAsync(a => a.Id == auditId);

    /// <summary>
    /// 2026-09-19 report redesign — only FAILED answers (IsChecked == false, which for a Count
    /// question means count &gt; 0; see SubmitAuditCommandHandler) become table rows. Severity is
    /// the *question's* own SeverityLevel (AuditQuestion.DefaultSeverity), not the auto-created
    /// ticket's escalated severity; a legacy stored value that isn't a defined enum member
    /// (older rows hold "0") is treated as "no severity".
    /// </summary>
    public async Task<AuditReportViewModel> BuildReportAsync(Audit audit)
    {
        var supervisor = await _userManager.FindByIdAsync(audit.SupervisorId);
        var manager = await _userManager.Users.FirstOrDefaultAsync(u => u.ManagedBranchId == audit.BranchId);

        var reportTickets = await _context.Tickets
            .Where(t => t.SourceAuditAnswer != null && t.SourceAuditAnswer.AuditId == audit.Id)
            .OrderBy(t => t.Id)
            .Select(t => new ReportTicketRow
            {
                Id = t.Id,
                TypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                Description = t.Description,
                Severity = t.Severity.ToString(),
                Status = t.Status.ToString(),
                SourceAuditAnswerId = t.SourceAuditAnswerId,
                DepartmentName = t.AssignedToDepartment == null
                    ? null
                    : (UiLanguage.IsEnglish && t.AssignedToDepartment.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment.Name),
                DueDate = t.DueDate
            })
            .ToListAsync();
        var generatedTicketsCount = reportTickets.Count;
        var ticketByAnswerId = reportTickets
            .Where(t => t.SourceAuditAnswerId.HasValue)
            .GroupBy(t => t.SourceAuditAnswerId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        // مجموع أوزان أسئلة YesNo اللي اتجاوب عليها — نفس مقام معادلة السكور في SubmitAuditCommandHandler.
        var yesNoTotalWeight = audit.Answers
            .Where(a => a.Question.QuestionType == QuestionType.YesNo)
            .Sum(a => a.Question.Weight);

        var failed = audit.Answers
            .Where(a => !a.IsChecked)
            .OrderBy(a => a.Question.Category.Order).ThenBy(a => a.Question.Order)
            .Select(a =>
            {
                var q = a.Question;
                decimal deduction;
                CountDeductionBreakdown? countBreakdown = null;
                if (q.QuestionType == QuestionType.Count)
                {
                    // 2026-10-09: the deduction stored at submit time wins — nothing is recalculated
                    // with today's rule. The formula is shown only while the question's current
                    // values still give that stored number (it may have been edited since). Rows
                    // from before 2026-10-09 have none: explained with the old rule they were scored with.
                    var count = a.CountValue ?? 0;
                    if (a.CountDeduction is { } stored)
                    {
                        var current = CountQuestionScoring.Calculate(q, count);
                        countBreakdown = current.Deduction == stored ? current : null;
                        deduction = stored;
                    }
                    else
                    {
                        countBreakdown = CountQuestionScoring.CalculateLegacy(q, count);
                        deduction = countBreakdown.Deduction;
                    }
                }
                else
                    deduction = yesNoTotalWeight == 0 ? 0 : Math.Round(q.Weight / yesNoTotalWeight * 100, 1);

                return new FailedItemRow
                {
                    CategoryName = UiLanguage.Pick(q.Category.Name, q.Category.NameEn),
                    QuestionId = q.Id,
                    QuestionText = UiLanguage.Pick(q.Text, q.TextEn),
                    Severity = q.DefaultSeverity.HasValue && Enum.IsDefined(q.DefaultSeverity.Value)
                        ? q.DefaultSeverity.Value.ToString()
                        : null,
                    QuestionType = q.QuestionType.ToString(),
                    CountValue = a.CountValue,
                    Deduction = deduction,
                    CountBreakdown = countBreakdown,
                    Notes = a.Notes,
                    PhotoUrls = a.Attachments.Select(att => att.FileUrl).ToList(),
                    OccurrenceCount = a.OccurrenceCount,
                    CorrectedOnSite = a.CorrectedOnSite,
                    CorrectionNote = a.CorrectionNote,
                    Ticket = ticketByAnswerId.GetValueOrDefault(a.Id)
                };
            })
            .ToList();

        // 2026-09-19: donut is by severity (not category). Colors match the .badge-high/-medium/-low
        // badges (red / amber / gray). Items whose question has no severity set can't be placed in
        // High/Medium/Low, so they get their own "غير محدد" slice — shown only when non-empty —
        // which keeps the donut's total equal to the number of failed items.
        var bySeverity = new List<SeveritySlice>
        {
            new() { Label = UiText.T("عالية"),  Color = "#ef4444", Count = failed.Count(f => f.Severity == nameof(SeverityLevel.High)) },
            new() { Label = UiText.T("متوسطة"), Color = "#f59e0b", Count = failed.Count(f => f.Severity == nameof(SeverityLevel.Medium)) },
            new() { Label = UiText.T("منخفضة"), Color = "#6b7280", Count = failed.Count(f => f.Severity == nameof(SeverityLevel.Low)) }
        };
        var unspecified = failed.Count(f => f.Severity is null);
        if (unspecified > 0)
            bySeverity.Add(new SeveritySlice { Label = UiText.T("غير محدد"), Color = "#cbd5e1", Count = unspecified });

        return new AuditReportViewModel
        {
            AuditId = audit.Id,
            BranchName = UiLanguage.Pick(audit.Branch.Name, audit.Branch.NameEn),
            SupervisorName = supervisor?.FullName ?? UiText.T("غير معروف"),
            ManagerName = manager?.FullName,
            ManagerEmail = manager?.Email,
            ManagerPhone = manager?.PhoneNumber,
            VisitDate = audit.VisitDate,
            TotalScore = audit.TotalScore,
            GeneratedTicketsCount = generatedTicketsCount,
            TotalItemsCount = audit.Answers.Count,
            CriticalViolationsCount = failed.Count(f => f.Severity == nameof(SeverityLevel.High)),
            CategoryScores = audit.CategoryScores
                .Select(cs => new CategoryScoreRow { CategoryName = UiLanguage.Pick(cs.Category.Name, cs.Category.NameEn), Score = cs.Score })
                .ToList(),
            FailedBySeverity = bySeverity,
            FailedItems = failed,
            Tickets = reportTickets
        };
    }
}
