using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

public class SubmitAuditCommandHandler : IRequestHandler<SubmitAuditCommand, SubmitAuditResult>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;

    public SubmitAuditCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser)
    {
        _context = context;
        _currentUser = currentUser;
    }

    public async Task<SubmitAuditResult> Handle(SubmitAuditCommand request, CancellationToken cancellationToken)
    {
        var supervisorId = _currentUser.UserId
            ?? throw new ValidationAppException("Supervisor", "المستخدم غير معروف.");

        // 1) تأكيد إن المشرف ده فعلاً مربوط بالفرع ده
        var isAssigned = await _context.SupervisorBranches
            .AnyAsync(sb => sb.SupervisorId == supervisorId && sb.BranchId == request.BranchId, cancellationToken);

        if (!isAssigned)
            throw new ValidationAppException("BranchId", "أنت غير مصرح لك بعمل زيارة لهذا الفرع.");

        // 1.5) مش مسموح بأكتر من زيارة/تدقيق لنفس الفرع في نفس اليوم (لأي مشرف، مش بس المشرف الحالي)
        var visitDateOnly = request.VisitDate.Date;
        var alreadyAuditedToday = await _context.Audits
            .AnyAsync(a => a.BranchId == request.BranchId && a.VisitDate.Date == visitDateOnly, cancellationToken);

        if (alreadyAuditedToday)
            throw new ValidationAppException("BranchId", "تم عمل تدقيق لهذا الفرع اليوم بالفعل. لا يمكن إجراء أكثر من زيارة لنفس الفرع في نفس اليوم.");

        // 2) تحميل كل أسئلة القالب (مع الكاتيجوري) عشان نتأكد من التغطية ونحسب الأوزان
        var questions = await _context.AuditQuestions
            .Include(q => q.Category)
            .Where(q => q.Category.TemplateId == request.TemplateId && q.IsActive)
            .ToListAsync(cancellationToken);

        if (questions.Count == 0)
            throw new ValidationAppException("TemplateId", "لا توجد أسئلة فعالة لهذا القالب.");

        var questionsById = questions.ToDictionary(q => q.Id);

        var missing = questions.Select(q => q.Id).Except(request.Answers.Select(a => a.QuestionId)).ToList();
        if (missing.Count > 0)
            throw new ValidationAppException("Answers", "لازم تجاوب على كل الأسئلة قبل الإرسال.");

        // 3) فاليديشن الصورة الإجبارية على الأسئلة السلبية
        foreach (var answer in request.Answers.Where(a => !a.IsChecked))
        {
            var question = questionsById[answer.QuestionId];
            if (question.RequiresPhotoOnNegative && answer.PhotoUrls.Count == 0)
                throw new ValidationAppException("Answers", $"السؤال \"{question.Text}\" يتطلب إرفاق صورة عند الإجابة بـ لا.");
        }

        // 4) بناء الـ Audit
        var audit = new Audit
        {
            TemplateId = request.TemplateId,
            BranchId = request.BranchId,
            SupervisorId = supervisorId,
            VisitDate = request.VisitDate,
            SubmittedAt = DateTime.UtcNow
        };
        _context.Audits.Add(audit);

        var generatedTickets = new List<Ticket>();

        foreach (var dto in request.Answers)
        {
            var question = questionsById[dto.QuestionId];

            var answer = new AuditAnswer
            {
                Audit = audit,
                QuestionId = dto.QuestionId,
                IsChecked = dto.IsChecked,
                Notes = dto.Notes
            };

            if (!dto.IsChecked)
            {
                // كام مرة اتقال "لا" على السؤال ده في نفس الفرع قبل كده (+ المرة دي)
                var previousNegativeCount = await _context.AuditAnswers
                    .Include(a => a.Audit)
                    .Where(a => a.QuestionId == dto.QuestionId
                                && !a.IsChecked
                                && a.Audit.BranchId == request.BranchId)
                    .CountAsync(cancellationToken);

                answer.OccurrenceCount = previousNegativeCount + 1;

                foreach (var url in dto.PhotoUrls)
                {
                    answer.Attachments.Add(new AuditAnswerAttachment { FileUrl = url });
                }

                if (question.IsTicketTrigger)
                {
                    var severity = CalculateSeverity(answer.OccurrenceCount.Value, question.DefaultSeverity);

                    // الوصف = نص سؤال الاستبيان اللي سبب فتح التذكرة (مش ملاحظات المشرف الحرة)،
                    // عشان مدير الفرع يعرف بالظبط أي بند فشل. لو المشرف كتب ملاحظة، بتتضاف كسياق إضافي.
                    var ticketDescription = string.IsNullOrWhiteSpace(dto.Notes)
                        ? question.Text
                        : $"{question.Text} — {dto.Notes}";

                    var ticket = new Ticket
                    {
                        TicketTypeId = question.DefaultTicketTypeId
                            ?? throw new ValidationAppException("TicketType", $"السؤال \"{question.Text}\" مفعل له Ticket لكن بدون نوع افتراضي."),
                        BranchId = request.BranchId,
                        SourceAuditAnswer = answer,
                        CreatedManually = false,
                        CreatedById = supervisorId,
                        Severity = severity,
                        Status = TicketStatus.Open,
                        Description = ticketDescription
                    };

                    _context.Tickets.Add(ticket);
                    generatedTickets.Add(ticket);
                    answer.GeneratedTicket = ticket;

                    // أول سطر في سجل حالة التذكرة
                    _context.TicketStatusLogs.Add(new TicketStatusLog
                    {
                        Ticket = ticket,
                        Status = TicketStatus.Open,
                        ChangedById = supervisorId,
                        ChangedAt = DateTime.UtcNow,
                        Notes = "تم إنشاء التذكرة تلقائيًا من إجابة سلبية في زيارة تدقيق."
                    });
                }
            }

            _context.AuditAnswers.Add(answer);
        }

        // 5) حساب السكور الإجمالي بالوزن
        var totalWeight = questions.Sum(q => q.Weight);
        var achievedWeight = request.Answers
            .Where(a => a.IsChecked)
            .Sum(a => questionsById[a.QuestionId].Weight);

        audit.TotalScore = totalWeight == 0 ? 0 : Math.Round(achievedWeight / totalWeight * 100, 2);

        // 6) سكور كل كاتيجوري (توضيحي بس - مش داخل في السكور الكلي)
        var categoryResults = new List<CategoryScoreDto>();
        foreach (var categoryGroup in questions.GroupBy(q => q.Category))
        {
            var categoryQuestions = categoryGroup.ToList();
            var categoryTotalWeight = categoryQuestions.Sum(q => q.Weight);
            var categoryAchievedWeight = request.Answers
                .Where(a => a.IsChecked && categoryQuestions.Any(q => q.Id == a.QuestionId))
                .Sum(a => questionsById[a.QuestionId].Weight);

            var categoryScore = categoryTotalWeight == 0
                ? 0
                : Math.Round(categoryAchievedWeight / categoryTotalWeight * 100, 2);

            _context.AuditCategoryScores.Add(new AuditCategoryScore
            {
                Audit = audit,
                CategoryId = categoryGroup.Key.Id,
                Score = categoryScore
            });

            categoryResults.Add(new CategoryScoreDto
            {
                CategoryId = categoryGroup.Key.Id,
                CategoryName = categoryGroup.Key.Name,
                Score = categoryScore
            });
        }

        await _context.SaveChangesAsync(cancellationToken);

        return new SubmitAuditResult
        {
            AuditId = audit.Id,
            TotalScore = audit.TotalScore,
            CategoryScores = categoryResults,
            GeneratedTicketIds = generatedTickets.Select(t => t.Id).ToList()
        };
    }

    /// <summary>
    /// أول مرة = Low، تاني مرة = Medium، تالت مرة وأكتر = High.
    /// لو السؤال له DefaultSeverity أعلى من المحسوب تلقائيًا، ناخد الأعلى.
    /// </summary>
    private static SeverityLevel CalculateSeverity(int occurrenceCount, SeverityLevel? questionDefault)
    {
        var byOccurrence = occurrenceCount switch
        {
            1 => SeverityLevel.Low,
            2 => SeverityLevel.Medium,
            _ => SeverityLevel.High
        };

        if (questionDefault.HasValue && questionDefault.Value > byOccurrence)
            return questionDefault.Value;

        return byOccurrence;
    }
}
