using BranchAudit.Domain.Permissions;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Common.Services;
using BranchAudit.Application.Tickets;
using BranchAudit.Application.Visits;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Audits.Commands.SubmitAudit;

/// <summary>
/// 2026-09-19: Visit became the entry point of the audit process — this handler no longer
/// accepts a free BranchId/TemplateId from the client. It loads the Visit by VisitId and
/// derives Branch/Template from it, after verifying the visit belongs to the caller, is due
/// today, and hasn't already been completed. This supersedes both the old SupervisorBranch check
/// and the old "one audit per branch per day" rule — a Visit is now the sole gate, and each
/// Visit already has its own unique (Supervisor, Branch, Date) combination by construction, so a
/// second audit against the same Visit is blocked by IsCompleted alone.
///
/// 2026-10-09 — TEMPORARY «إعادة الزيارة»: also handles <see cref="ResubmitAuditCommand"/> (isRevisit).
/// Same code path for answers, ticket creation (incl. maintenance routing + work order) and scoring;
/// the differences are marked "revisit" below: the switch + rule checks instead of the date/completed
/// checks, the template's question set = the questions the audit already answered, the existing Audit /
/// AuditAnswer / AuditCategoryScore rows are overwritten in place, and the old untouched tickets are
/// deleted first — all in one Serializable transaction that re-checks AuditRevisitRules.
/// </summary>
public class SubmitAuditCommandHandler : IRequestHandler<SubmitAuditCommand, SubmitAuditResult>,
    IRequestHandler<ResubmitAuditCommand, SubmitAuditResult>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationService _notifications;
    private readonly ITicketWorkOrderHook _workOrderHook;
    private readonly IFileStorageService _fileStorage;
    private readonly IBranchManagerLookup _branchManagers;

    public SubmitAuditCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, INotificationService notifications,
        ITicketWorkOrderHook workOrderHook, IFileStorageService fileStorage, IBranchManagerLookup branchManagers)
    {
        _context = context;
        _currentUser = currentUser;
        _notifications = notifications;
        _workOrderHook = workOrderHook;
        _fileStorage = fileStorage;
        _branchManagers = branchManagers;
    }

    public Task<SubmitAuditResult> Handle(SubmitAuditCommand request, CancellationToken cancellationToken) =>
        HandleCoreAsync(request, isRevisit: false, cancellationToken);

    public Task<SubmitAuditResult> Handle(ResubmitAuditCommand request, CancellationToken cancellationToken) =>
        HandleCoreAsync(request, isRevisit: true, cancellationToken);

    private async Task<SubmitAuditResult> HandleCoreAsync(SubmitAuditCommand request, bool isRevisit, CancellationToken cancellationToken)
    {
        // 2026-10-09: actorId = who is submitting; supervisorId (below) = the visit's supervisor, in whose
        // name the audit, its tickets and work orders are saved. Same person except a QualityManager's
        // «إعادة الزيارة» (ResubmitAuditCommand.OnBehalfOfSupervisor, set by the controller after the
        // RevisitAnyVisit policy) — then the QM shows up only in Audit.UpdatedBy.
        var actorId = _currentUser.UserId
            ?? throw new ValidationAppException("Supervisor", "المستخدم غير معروف.");
        var onBehalfOfSupervisor = isRevisit && request is ResubmitAuditCommand { OnBehalfOfSupervisor: true };

        // 1) تحميل الزيارة المطلوبة والتحقق إنها فعلاً بتاعة المشرف الحالي، مستحقة النهاردة
        // بالظبط، ولسه ما اتعملتش — نفس القيود اللي AuditsController.Create (GET) بيتحقق منها
        // قبل ما يعرض الاستبيان أصلًا، متكررة هنا كدفاع في العمق ضد أي POST مباشر يحاول يتخطاها.
        var visit = await _context.Visits
            .FirstOrDefaultAsync(v => v.Id == request.VisitId, cancellationToken);

        if (visit is null)
            throw new ValidationAppException("VisitId", "الزيارة المحددة غير موجودة.");

        if (visit.SupervisorId != actorId && !onBehalfOfSupervisor)
            throw new ValidationAppException("VisitId", "هذه الزيارة غير مخصصة لك.");
        var supervisorId = visit.SupervisorId;

        // 2026-10-01: زيارة اتلغت (soft cancel من صفحة الزيارات) مينفعش يتبدأ عليها تدقيق.
        if (visit.IsCancelled)
            throw new ValidationAppException("VisitId", "تم إلغاء هذه الزيارة.");

        // revisit (2026-10-09, TEMPORARY): لا قيد تاريخ ولا "اتعملت بالفعل" — بالعكس، لازم تكون اتعملت.
        // قاعدة "تدقيق واحد للزيارة" مش بتمنع هنا لأننا بنكتب على نفس الـ Audit مش بنعمل واحد جديد.
        Audit? revisitSnapshot = null;
        if (!isRevisit)
        {
            // 2026-09-19: AppClock.Today (توقيت العمل المحلي)، مش DateTime.UtcNow — انظر تعليق
            // AppClock نفسه للسبب: مقارنة تاريخ اختاره المستخدم بتاريخ UTC كانت بتقفل زيارات
            // "النهاردة" فعلًا لساعات كل يوم لأي منطقة زمنية قدام UTC.
            if (visit.ScheduledDate != AppClock.Today)
                throw new ValidationAppException("VisitId", "لا يمكن بدء هذه الزيارة إلا في تاريخها المحدد.");

            if (visit.IsCompleted || visit.AuditId.HasValue)
                throw new ValidationAppException("VisitId", "تم تنفيذ هذه الزيارة بالفعل.");
        }
        else
        {
            if (!await AuditRevisitRules.IsEnabledAsync(_context, cancellationToken))
                throw new ValidationAppException("VisitId", AuditRevisitRules.DisabledMessage);

            if (!visit.IsCompleted || !visit.AuditId.HasValue)
                throw new ValidationAppException("VisitId", "لا يمكن إعادة زيارة لم تُنفَّذ بعد.");

            // نسخة للقراءة بس (من غير tracking) — مصدر الأسئلة والصور الموجودة للتحقق تحت. الكتابة
            // الفعلية على نسخة متتبَّعة جوه الـ transaction (الخطوة 4).
            revisitSnapshot = await _context.Audits.AsNoTracking()
                .Include(a => a.Answers).ThenInclude(a => a.Attachments)
                .FirstOrDefaultAsync(a => a.Id == visit.AuditId.Value, cancellationToken)
                ?? throw new ValidationAppException("VisitId", "تقرير هذه الزيارة غير موجود.");

            if (revisitSnapshot.SupervisorId != supervisorId) // the audit must belong to the visit's supervisor
                throw new ValidationAppException("VisitId", "هذه الزيارة غير مخصصة لك.");
        }

        var branchId = visit.BranchId;
        var templateId = visit.TemplateId;

        // 2) تحميل كل أسئلة القالب (مع الكاتيجوري) عشان نتأكد من التغطية ونحسب الأوزان
        // revisit: نفس الأسئلة اللي اتجاوبت في التدقيق الأصلي (حتى لو اتوقفت بعدها) — النتيجة الجديدة
        // بتتحسب على نفس الاستبيان، مش على نسخة القالب الحالية.
        var questionsQuery = _context.AuditQuestions.Include(q => q.Category).AsQueryable();
        if (revisitSnapshot is null)
        {
            questionsQuery = questionsQuery.Where(q => q.Category.TemplateId == templateId && q.IsActive);
        }
        else
        {
            var revisitQuestionIds = revisitSnapshot.Answers.Select(a => a.QuestionId).Distinct().ToList();
            questionsQuery = questionsQuery.Where(q => revisitQuestionIds.Contains(q.Id));
        }
        var questions = await questionsQuery.ToListAsync(cancellationToken);

        if (questions.Count == 0)
            throw new ValidationAppException("TemplateId", "لا توجد أسئلة فعالة لهذا القالب.");

        var questionsById = questions.ToDictionary(q => q.Id);

        var missing = questions.Select(q => q.Id).Except(request.Answers.Select(a => a.QuestionId)).ToList();
        if (missing.Count > 0)
            throw new ValidationAppException("Answers", "لازم تجاوب على كل الأسئلة قبل الإرسال.");

        // 2026-10-09: إجابة على سؤال مش من الاستبيان كانت بتقع KeyNotFoundException (500) تحت.
        if (request.Answers.Any(a => !questionsById.ContainsKey(a.QuestionId)))
            throw new ValidationAppException("Answers", "في إجابة على سؤال ليس من هذا الاستبيان.");

        // revisit: الصور الموجودة اللي هتفضل — بس اللي فعلاً تبع إجابة نفس السؤال في التدقيق ده (أي id
        // تاني بيتجاهل). الإرسال العادي مالوش صور موجودة، فالقائمة بتتفضى.
        foreach (var dto in request.Answers)
        {
            var existingIds = revisitSnapshot?.Answers
                .Where(a => a.QuestionId == dto.QuestionId)
                .SelectMany(a => a.Attachments)
                .Select(att => att.Id)
                .ToHashSet() ?? new HashSet<int>();
            dto.KeepAttachmentIds = dto.KeepAttachmentIds.Where(existingIds.Contains).Distinct().ToList();
        }

        // 2.5) 2026-09-19: فاليديشن قيمة العدّاد لأسئلة Count (رقم صحيح 0 أو أكبر، لازم يكون موجود)
        foreach (var dto in request.Answers)
        {
            var question = questionsById[dto.QuestionId];
            if (question.QuestionType == QuestionType.Count && (!dto.CountValue.HasValue || dto.CountValue.Value < 0))
                throw new ValidationAppException("Answers", $"السؤال \"{question.Text}\" يحتاج رقم (0 أو أكبر).");
        }

        // 3) فاليديشن الصورة الإجبارية على الأسئلة السلبية — "سلبية" = لا لسؤال YesNo، أو عدد
        // أكبر من صفر لسؤال Count (2026-09-19).
        // revisit: الصور الموجودة اللي فضلت بتتحسب زي الجديدة بالظبط (PhotoCount).
        foreach (var dto in request.Answers)
        {
            var question = questionsById[dto.QuestionId];
            if (IsNegativeAnswer(question, dto) && question.RequiresPhotoOnNegative && PhotoCount(dto) == 0)
                throw new ValidationAppException("Answers", $"السؤال \"{question.Text}\" يتطلب إرفاق صورة.");

            // 2026-09-19: العكس كمان — الصورة الإجبارية دليل على مخالفة، فإرفاقها مع إجابة إيجابية
            // ("نعم" لسؤال YesNo، أو عدد = 0 لسؤال Count) تناقض ويترفض. نفس IsNegativeAnswer
            // المستخدمة فوق وفي فتح التذكرة، فالقطبية واحدة في الثلاث أماكن. بيتطبق على كل الأسئلة (مش
            // بس الإجبارية) — الصورة على إجابة إيجابية عمرها ما كانت بتتحفظ أصلاً، كانت بتتجاهل بصمت.
            if (!IsNegativeAnswer(question, dto) && PhotoCount(dto) > 0)
                throw new ValidationAppException("Answers",
                    $"السؤال \"{question.Text}\": لا يمكن إرفاق صورة مع إجابة \"مطابق\" — الصورة دليل على وجود مخالفة.");
        }

        // revisit: كل الكتابة من هنا لحد الآخر في transaction واحدة (Serializable عشان إعادة فحص التذاكر
        // تفضل صحيحة لحد الـ commit). null في الإرسال العادي — SaveChangesAsync واحدة زي الأول.
        // 2026-10-09: a part of a «زيارة مجمّعة» too — the group result is stored (or, on a revisit,
        // re-stored) after the answers are saved, in the same transaction; Serializable so two supervisors
        // submitting the last two parts at once can't both miss (or both store) the completion.
        var isGroupPart = visit.VisitGroupId.HasValue;
        await using var transaction = isRevisit || isGroupPart
            ? await _context.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        var removedPhotoUrls = new List<string>();
        // revisit: answers that still have a task someone already worked on (Done / has comments) — no second task for them.
        var answerIdsWithKeptTask = new HashSet<int>();

        // 4) بناء الـ Audit
        Audit audit;
        if (!isRevisit)
        {
            audit = new Audit
            {
                TemplateId = templateId,
                BranchId = branchId,
                SupervisorId = supervisorId,
                VisitDate = request.VisitDate,
                SubmittedAt = DateTime.UtcNow
            };
            _context.Audits.Add(audit);
        }
        else
        {
            // revisit: نفس الـ Audit (نفس الـ Id). VisitDate وSubmittedAt بيفضلوا زي ما هم — الزيارة حصلت
            // في يومها؛ UpdatedAt/UpdatedBy بيقولوا إنها اتعدلت.
            audit = await _context.Audits
                .Include(a => a.Answers).ThenInclude(a => a.Attachments)
                .Include(a => a.CategoryScores)
                .FirstAsync(a => a.Id == revisitSnapshot!.Id, cancellationToken);

            // إعادة فحص القاعدة 3 جوه الـ transaction: لو حد اشتغل على تذكرة من ساعة ما المشرف فتح الفورم.
            if ((await AuditRevisitRules.BlockedAuditIdsAsync(_context, new[] { audit.Id }, cancellationToken)).Count > 0)
                throw new ValidationAppException("VisitId", AuditRevisitRules.BlockedMessage);

            removedPhotoUrls.AddRange(await DeleteGeneratedTicketsAsync(audit, cancellationToken));
            answerIdsWithKeptTask = await DeleteUntouchedGeneratedTasksAsync(audit, cancellationToken);

            audit.UpdatedAt = DateTime.UtcNow;
            audit.UpdatedBy = actorId; // who really edited it (the QM when on behalf); SupervisorId is untouched
        }

        var generatedTickets = new List<Ticket>();
        var generatedTasks = new List<WorkTask>();

        // 2026-10-10: مديرين الفرع (للأسئلة اللي بتفتح مهمة بدل تذكرة) — بيتجابوا مرة واحدة بس لو فيه سؤال محتاجهم.
        var taskAssigneeIds = questions.Any(q => q.IsTaskTrigger)
            ? await _branchManagers.BranchManagerIdsAsync(branchId)
            : new List<string>();

        // 2026-10-08: تذكرة نوعها «نوع صيانة» (TicketType.IsMaintenance — مش بالاسم) بتتحول لقسم الصيانة
        // (Department.IsMaintenance) وقت الإنشاء، وأمر العمل بيتعمل بنفس hook شاشة Tickets/Create وفي نفس
        // الـ SaveChangesAsync. مفيش قسم صيانة نشط → التذكرة تفضل من غير قسم زي الأول (وبتظهر في تحذيرات
        // IDepartmentSetupService). النوع الموقوف لسه بيتحسب: الأسئلة القديمة بتفتح تذاكر بيه عادي.
        var maintenanceTicketTypeId = await _context.TicketTypes
            .Where(t => t.IsMaintenance)
            .Select(t => (int?)t.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var maintenanceDepartment = maintenanceTicketTypeId is null
            ? null
            : await _context.Departments.FirstOrDefaultAsync(d => d.IsMaintenance && d.IsActive, cancellationToken);

        foreach (var dto in request.Answers)
        {
            var question = questionsById[dto.QuestionId];
            var isNegative = IsNegativeAnswer(question, dto);

            // revisit: نفس صف AuditAnswer (نفس الـ Id) بيتكتب عليه؛ كل الحقول بتتعاد من الأول تحت.
            AuditAnswer answer;
            if (!isRevisit)
            {
                answer = new AuditAnswer { Audit = audit, QuestionId = dto.QuestionId };
            }
            else
            {
                answer = audit.Answers.First(a => a.QuestionId == dto.QuestionId);
                // الصور اللي المشرف شالها: الصف هنا، والملف بعد الـ commit (لو الحفظ فشل الملف يفضل).
                foreach (var attachment in answer.Attachments.Where(att => !dto.KeepAttachmentIds.Contains(att.Id)).ToList())
                {
                    answer.Attachments.Remove(attachment);
                    _context.AuditAnswerAttachments.Remove(attachment);
                    removedPhotoUrls.Add(attachment.FileUrl);
                }
                answer.OccurrenceCount = null;
                answer.CorrectedOnSite = false;
                answer.CorrectionNote = null;
            }

            // IsChecked مشتقة من isNegative لسؤال Count (مفيش "نعم/لا" حقيقي منه) — انظر
            // تعليق AuditAnswer.IsChecked لسبب إننا محتاجينها متسقة برضه للأسئلة دي.
            answer.IsChecked = !isNegative;
            answer.CountValue = question.QuestionType == QuestionType.Count ? dto.CountValue : null;
            // 2026-10-09: الخصم بيتخزن وقت الإرسال (التقرير بيعرضه من هنا، مش بيعيد حسابه).
            answer.CountDeduction = question.QuestionType == QuestionType.Count
                ? CountQuestionScoring.Deduction(question, dto.CountValue ?? 0)
                : null;
            answer.Notes = dto.Notes;

            if (isNegative)
            {
                // كام مرة كانت إجابة السؤال ده "سلبية" في نفس الفرع قبل كده (+ المرة دي) — نفس
                // المنطق لسؤال YesNo وCount، لأن IsChecked فوق بتعكس "سلبية" للاتنين.
                // revisit: من غير إجابات التدقيق ده نفسه (لسه متخزنة بالقيم القديمة)، ومن غير أي
                // تدقيق اتعمل بعده — التكرار يفضل "لحد يوم الزيارة" زي ما اتحسب أول مرة.
                var previousNegatives = _context.AuditAnswers
                    .Include(a => a.Audit)
                    .Where(a => a.QuestionId == dto.QuestionId
                                && !a.IsChecked
                                && a.Audit.BranchId == branchId);
                if (isRevisit)
                {
                    var auditId = audit.Id;
                    var submittedAt = audit.SubmittedAt;
                    previousNegatives = previousNegatives.Where(a => a.AuditId != auditId && a.Audit.SubmittedAt < submittedAt);
                }
                var previousNegativeCount = await previousNegatives.CountAsync(cancellationToken);

                answer.OccurrenceCount = previousNegativeCount + 1;

                // 2026-10-01: "تم التصحيح في الموقع" — بيتسجل على الإجابة السلبية بس (على الإيجابية
                // بيتجاهل لأننا جوه if (isNegative)). الخصم والتكرار والخطورة والصور زي ما هي بالظبط؛
                // الفرق الوحيد إن البند ده مبيفتحش تذكرة (تحت).
                if (dto.CorrectedOnSite)
                {
                    answer.CorrectedOnSite = true;
                    answer.CorrectionNote = string.IsNullOrWhiteSpace(dto.CorrectionNote) ? null : dto.CorrectionNote.Trim();
                }

                foreach (var url in dto.PhotoUrls)
                {
                    answer.Attachments.Add(new AuditAnswerAttachment { FileUrl = url });
                }

                if (question.IsTicketTrigger && !answer.CorrectedOnSite)
                {
                    // 2026-10-02: القاعدة نفسها في TicketSeverityRules (مشتركة مع صفحة مدير الفرع).
                    var severity = TicketSeverityRules.ForOccurrence(answer.OccurrenceCount.Value, question.DefaultSeverity);

                    // الوصف = نص سؤال الاستبيان اللي سبب فتح التذكرة (مش ملاحظات المشرف الحرة)،
                    // عشان مدير الفرع يعرف بالظبط أي بند فشل. لسؤال Count بنضيف العدد نفسه —
                    // "3 مرات" أوضح بكتير من مجرد "فشل" من غير رقم. لو المشرف كتب ملاحظة، بتتضاف
                    // كسياق إضافي في الحالتين.
                    var ticketDescription = BuildTicketDescription(question, dto);

                    var ticket = new Ticket
                    {
                        TicketTypeId = question.DefaultTicketTypeId
                            ?? throw new ValidationAppException("TicketType", $"السؤال \"{question.Text}\" مفعل له Ticket لكن بدون نوع افتراضي."),
                        BranchId = branchId,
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

                    if (maintenanceDepartment is not null && ticket.TicketTypeId == maintenanceTicketTypeId)
                    {
                        ticket.AssignedToDepartment = maintenanceDepartment;
                        await _workOrderHook.AttachIfMaintenanceAsync(ticket, maintenanceDepartment, supervisorId);
                    }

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

                // 2026-10-10: «يفتح مهمة لمدير الفرع» — بديل التذكرة (السؤال مايبقاش الاتنين). نسخة لكل مدير
                // للفرع بنفس الـ BatchId (زي مهمة "فرع" من شاشة المهام). مفيش مدير فرع → مفيش مهمة، والتدقيق
                // بيتسجل عادي (مايقعش عشان كده). revisit: لو المهمة القديمة اتشغل عليها بتفضل ومش بنعمل تانية.
                if (question.IsTaskTrigger && !question.IsTicketTrigger && !answer.CorrectedOnSite
                    && taskAssigneeIds.Count > 0 && !(isRevisit && answerIdsWithKeptTask.Contains(answer.Id)))
                {
                    var title = $"{question.Reference} — {question.Text}";
                    if (title.Length > 200) title = title[..199] + "…";
                    var description = BuildTicketDescription(question, dto);
                    if (description.Length > 2000) description = description[..1999] + "…";
                    var batchId = Guid.NewGuid();

                    foreach (var assigneeId in taskAssigneeIds)
                    {
                        var task = new WorkTask
                        {
                            Title = title,
                            Description = description,
                            AssignedToUserId = assigneeId,
                            CreatedByUserId = supervisorId,
                            CreatedBy = supervisorId,
                            Status = WorkTaskStatus.Pending,
                            Target = WorkTaskTarget.Branch,
                            BranchId = branchId,
                            BatchId = batchId,
                            SourceAuditAnswer = answer
                        };
                        _context.WorkTasks.Add(task);
                        generatedTasks.Add(task);
                    }
                }
            }

            if (!isRevisit) // revisit: the row is already tracked (loaded with the audit)
                _context.AuditAnswers.Add(answer);
        }

        // 5) حساب السكور الإجمالي — 2026-09-19: بقى خطوتين مختلفتين تمامًا، مش صيغة واحدة، لأن
        // النوعين بيشتغلوا بمنطق مختلف جوهريًا:
        //   - أسئلة YesNo: زي ما كانت بالظبط — نسبة (مجموع أوزان الإجابات الإيجابية / مجموع كل
        //     الأوزان) * 100. لو مفيش أي سؤال YesNo في القالب أصلًا (كله Count)، البداية 100 —
        //     مفيش "نسبة تحقق" تتحسب من صفر سؤال، فالمنطقي إننا نبدأ من الدرجة الكاملة ونخصم منها،
        //     مش نبدأ من صفر ونحاول "نحقق" حاجة مالهاش معنى هنا. الحالة دي ما كانتش ممكنة قبل
        //     النهاردة (كل الأسئلة كانت YesNo)، فده مايغيّرش أي سلوك موجود فعلاً.
        //   - أسئلة Count: مش بتدخل في النسبة خالص — بتطرح نقاط بعد ما النسبة تتحسب.
        //     الخصم لكل سؤال = CountQuestionScoring (2026-10-09: العدد 1 = الوزن، ومن 2 =
        //     min(العدد × PointsPerUnit, MaxDeduction))، وبعدين بنجمع خصومات كل
        //     أسئلة Count ونطرحها من نتيجة الـ YesNo، ونمنع السكور النهائي إنه ينزل تحت صفر.
        //     الخصم موجب دايمًا، فالسكور عمره ما يعدّي baseScore (≤ 100).
        var yesNoQuestions = questions.Where(q => q.QuestionType == QuestionType.YesNo).ToList();
        var totalWeight = yesNoQuestions.Sum(q => q.Weight);
        var achievedWeight = request.Answers
            .Where(a => a.IsChecked && questionsById[a.QuestionId].QuestionType == QuestionType.YesNo)
            .Sum(a => questionsById[a.QuestionId].Weight);
        var totalDeduction = request.Answers
            .Where(a => questionsById[a.QuestionId].QuestionType == QuestionType.Count)
            .Sum(a => CountQuestionScoring.Deduction(questionsById[a.QuestionId], a.CountValue ?? 0));

        // 2026-10-09: the formula itself moved to AuditScoreFormula (unchanged) — the «زيارة مجمّعة»
        // combined score (GroupVisitScoring) uses the same one.
        audit.TotalScore = AuditScoreFormula.Score(totalWeight, achievedWeight, totalDeduction);

        // 6) سكور كل كاتيجوري (توضيحي بس - مش داخل في السكور الكلي) — نفس منطق الخطوة 5 بالظبط،
        // بس مقصور على أسئلة الكاتيجوري دي وحدها.
        var categoryResults = new List<CategoryScoreDto>();
        foreach (var categoryGroup in questions.GroupBy(q => q.Category))
        {
            var categoryQuestions = categoryGroup.ToList();
            var categoryYesNoQuestions = categoryQuestions.Where(q => q.QuestionType == QuestionType.YesNo).ToList();
            var categoryTotalWeight = categoryYesNoQuestions.Sum(q => q.Weight);
            var categoryAchievedWeight = request.Answers
                .Where(a => a.IsChecked && categoryYesNoQuestions.Any(q => q.Id == a.QuestionId))
                .Sum(a => questionsById[a.QuestionId].Weight);
            var categoryDeduction = request.Answers
                .Where(a => categoryQuestions.Any(q => q.Id == a.QuestionId && q.QuestionType == QuestionType.Count))
                .Sum(a => CountQuestionScoring.Deduction(questionsById[a.QuestionId], a.CountValue ?? 0));

            var categoryScore = AuditScoreFormula.Score(categoryTotalWeight, categoryAchievedWeight, categoryDeduction);

            // revisit: نفس الصف (فهرس فريد على AuditId + CategoryId) — بيتعدل بدل ما يتضاف.
            var existingCategoryScore = isRevisit
                ? audit.CategoryScores.FirstOrDefault(cs => cs.CategoryId == categoryGroup.Key.Id)
                : null;
            if (existingCategoryScore is not null)
            {
                existingCategoryScore.Score = categoryScore;
            }
            else
            {
                _context.AuditCategoryScores.Add(new AuditCategoryScore
                {
                    Audit = audit,
                    CategoryId = categoryGroup.Key.Id,
                    Score = categoryScore
                });
            }

            categoryResults.Add(new CategoryScoreDto
            {
                CategoryId = categoryGroup.Key.Id,
                CategoryName = categoryGroup.Key.Name,
                Score = categoryScore
            });
        }

        // 7) اقفل الزيارة: اربطها بالـ Audit الجديد عن طريق الـ navigation property (بدل
        // AuditId مباشرة) عشان EF Core يظبط الـ FK لوحده بعد ما الـ audit ياخد الـ Id بتاعه —
        // كله في نفس SaveChangesAsync، زي أي حتة تانية في الكودبيز بتربط كيانين جداد ببعض.
        // revisit: الزيارة متقفلة ومربوطة بنفس الـ Audit من أول مرة، والتكرار اتمد وقتها — مفيش حاجة هنا.
        if (!isRevisit)
            await CompleteVisitAsync(visit, audit, cancellationToken);

        await _context.SaveChangesAsync(cancellationToken);

        // 2026-10-09: «زيارة مجمّعة» — last part in → store the combined result (GroupVisitScoring); a
        // revisit of a part of a closed group → re-store it. Same transaction as the answers above.
        VisitGroup? completedGroup = null;
        if (isGroupPart)
        {
            completedGroup = await VisitGroupResults.AfterPartSubmittedAsync(_context, visit.VisitGroupId!.Value, isRevisit, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        if (completedGroup is not null)
            await _notifications.NotifyPermissionHoldersAsync(PermissionCatalog.DecideVisitGroups, VisitGroupResults.ResultMessage(completedGroup),
                NotificationEntityType.VisitGroup, completedGroup.Id, excludeUserId: actorId, cancellationToken);

        // revisit: ملفات الصور اللي اتشالت — بعد الـ commit بس، فلو الحفظ فشل الملفات تفضل سليمة.
        foreach (var url in removedPhotoUrls.Distinct())
            await _fileStorage.DeleteAsync(url, cancellationToken);

        // 2026-09-26: tell each auto-generated ticket's Handler (the branch manager, or — 2026-10-08 —
        // the maintenance department's manager for a maintenance-type ticket). After the save, so the tickets have ids; a
        // notification failure is logged inside the service and never fails the submission.
        await _notifications.NotifyTicketAssignedAsync(generatedTickets.Select(t => t.Id), excludeUserId: actorId, cancellationToken);

        // 2026-10-10: the branch manager's audit-generated tasks (AuditQuestion.IsTaskTrigger).
        if (generatedTasks.Count > 0)
        {
            var visitDate = audit.VisitDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            await _notifications.NotifyManyAsync(
                generatedTasks.Select(t => (t.AssignedToUserId, $"مهمة جديدة من زيارة تدقيق {visitDate}: {t.Title}", t.Id)).ToList(),
                NotificationEntityType.Task, cancellationToken);
        }

        return new SubmitAuditResult
        {
            AuditId = audit.Id,
            TotalScore = audit.TotalScore,
            CategoryScores = categoryResults,
            GeneratedTicketIds = generatedTickets.Select(t => t.Id).ToList()
        };
    }

    /// <summary>Step 7 of a normal submit (moved out of HandleCoreAsync unchanged on 2026-10-09).</summary>
    private async Task CompleteVisitAsync(Visit visit, Audit audit, CancellationToken cancellationToken)
    {
        visit.Audit = audit;
        visit.IsCompleted = true;

        // 2026-10-09: a part of a recurring «زيارة مجمّعة» — the GROUP series is topped up (same "last
        // generated occurrence" trigger as below; parts themselves are never recurring).
        if (visit.VisitGroupId.HasValue)
        {
            var group = await _context.VisitGroups
                .Where(g => g.Id == visit.VisitGroupId.Value)
                .Select(g => new { g.RecurrenceGroupId, g.ScheduledDate })
                .FirstAsync(cancellationToken);
            if (group.RecurrenceGroupId is Guid seriesId
                && group.ScheduledDate == await _context.VisitGroups.Where(g => g.RecurrenceGroupId == seriesId).MaxAsync(g => g.ScheduledDate, cancellationToken))
                await VisitGroupRules.ExtendSeriesAsync(_context, seriesId, cancellationToken);
            return;
        }

        // لو دي آخر مناسبة متولّدة في مجموعة التكرار بتاعتها، ولّد الدفعة الجاية على طول (تجربة
        // أسرع من انتظار أول مرة حد يفتح قائمة الزيارات القادمة — انظر كمان
        // IVisitRecurrenceService.TopUpRecurringVisitsAsync اللي بيغطي حالة "فاتت من غير ما تتعمل" كمان).
        // 2026-10-01: سلسلة اتوقفت ("دي وكل اللي بعدها" → RecurrenceEndDate) متتمدش تاني. الـ max
        // date بيشمل الصفوف الملغية عمدًا: الصف الملغي بيفضل حاجز تاريخه، فمبيتولدش من جديد.
        if (visit.RecurrenceType != RecurrenceType.None && visit.RecurrenceGroupId.HasValue && visit.RecurrenceEndDate is null)
        {
            var maxDateInGroup = await _context.Visits
                .Where(v => v.RecurrenceGroupId == visit.RecurrenceGroupId)
                .MaxAsync(v => v.ScheduledDate, cancellationToken);

            if (visit.ScheduledDate == maxDateInGroup)
            {
                var newDates = VisitRecurrenceGenerator.GenerateOccurrences(
                    maxDateInGroup, maxDateInGroup.AddMonths(3), visit.RecurrenceType);

                foreach (var d in newDates)
                {
                    _context.Visits.Add(new Visit
                    {
                        SupervisorId = visit.SupervisorId,
                        BranchId = visit.BranchId,
                        TemplateId = visit.TemplateId,
                        ScheduledDate = d,
                        CreatedByUserId = visit.CreatedByUserId,
                        RecurrenceType = visit.RecurrenceType,
                        RecurrenceGroupId = visit.RecurrenceGroupId,
                        IsCompleted = false
                    });
                }
            }
        }
    }

    /// <summary>
    /// 2026-10-09 — TEMPORARY «إعادة الزيارة»: deletes every ticket auto-created from this audit's
    /// answers, with their stage-1 work orders (+ stage logs), status-log rows, attachments, any
    /// approval-log rows, and the bell notifications that point at them (they would open a 404). The
    /// caller has already checked AuditRevisitRules inside the same transaction, so these tickets are
    /// all Open and untouched. Saved here (first SaveChangesAsync of the transaction) because the new
    /// tickets reuse the same AuditAnswer ids and Ticket.SourceAuditAnswerId has a unique index.
    /// Returns the deleted attachments' file URLs (deleted from disk after the commit).
    /// </summary>
    private async Task<List<string>> DeleteGeneratedTicketsAsync(Audit audit, CancellationToken cancellationToken)
    {
        var auditId = audit.Id;
        var oldTickets = await _context.Tickets
            .Include(t => t.StatusLogs)
            .Include(t => t.Attachments)
            .Where(t => t.SourceAuditAnswer != null && t.SourceAuditAnswer.AuditId == auditId)
            .ToListAsync(cancellationToken);
        if (oldTickets.Count == 0)
            return new List<string>();

        var oldTicketIds = oldTickets.Select(t => t.Id).ToList();
        var oldWorkOrders = await _context.WorkOrders
            .Include(w => w.StageLogs)
            .Where(w => oldTicketIds.Contains(w.TicketId))
            .ToListAsync(cancellationToken);
        var oldWorkOrderIds = oldWorkOrders.Select(w => w.Id).ToList();

        var staleNotifications = await _context.Notifications
            .Where(n => (n.RelatedEntityType == NotificationEntityType.Ticket && oldTicketIds.Contains(n.RelatedEntityId))
                        || (n.RelatedEntityType == NotificationEntityType.WorkOrder && oldWorkOrderIds.Contains(n.RelatedEntityId)))
            .ToListAsync(cancellationToken);
        var approvalLogs = await _context.MaintenanceApprovalLogs
            .Where(l => l.WorkOrderId != null && oldWorkOrderIds.Contains(l.WorkOrderId.Value))
            .ToListAsync(cancellationToken);

        // Unlink first so the answers don't keep pointing at a deleted (then detached) ticket.
        foreach (var answer in audit.Answers)
            answer.GeneratedTicket = null;

        var fileUrls = oldTickets.SelectMany(t => t.Attachments).Select(a => a.FileUrl).ToList();

        _context.Notifications.RemoveRange(staleNotifications);
        _context.MaintenanceApprovalLogs.RemoveRange(approvalLogs);
        _context.WorkOrderStageLogs.RemoveRange(oldWorkOrders.SelectMany(w => w.StageLogs));
        _context.WorkOrders.RemoveRange(oldWorkOrders);
        _context.TicketStatusLogs.RemoveRange(oldTickets.SelectMany(t => t.StatusLogs));
        _context.TicketAttachments.RemoveRange(oldTickets.SelectMany(t => t.Attachments));
        _context.Tickets.RemoveRange(oldTickets);

        await _context.SaveChangesAsync(cancellationToken);
        return fileUrls;
    }

    /// <summary>
    /// 2026-10-10 — TEMPORARY «إعادة الزيارة»: deletes the tasks auto-created from this audit's answers that nobody
    /// worked on yet (every copy of the batch still Pending, no comments in its thread), with their bell
    /// notifications; the submit then recreates them from the new answers. A batch someone already worked on stays
    /// as is — its answer id is returned so no second task is created for it.
    /// </summary>
    private async Task<HashSet<int>> DeleteUntouchedGeneratedTasksAsync(Audit audit, CancellationToken cancellationToken)
    {
        var auditId = audit.Id;
        var oldTasks = await _context.WorkTasks
            .Where(t => t.SourceAuditAnswer != null && t.SourceAuditAnswer.AuditId == auditId)
            .ToListAsync(cancellationToken);
        if (oldTasks.Count == 0)
            return new HashSet<int>();

        var batchIds = oldTasks.Where(t => t.BatchId.HasValue).Select(t => t.BatchId!.Value).Distinct().ToList();
        var commentedBatchIds = (await _context.TaskComments
            .Where(c => batchIds.Contains(c.BatchId))
            .Select(c => c.BatchId)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();
        // 2026-10-12 (Trello board): attachments, labels or checklist items also mean someone worked on it.
        commentedBatchIds.UnionWith(await _context.TaskAttachments
            .Where(a => batchIds.Contains(a.BatchId)).Select(a => a.BatchId).Distinct().ToListAsync(cancellationToken));
        commentedBatchIds.UnionWith(await _context.WorkTaskLabels
            .Where(l => batchIds.Contains(l.BatchId)).Select(l => l.BatchId).Distinct().ToListAsync(cancellationToken));
        var oldTaskIds = oldTasks.Select(t => t.Id).ToList();
        var taskIdsWithChecklist = (await _context.TaskChecklistItems
            .Where(i => oldTaskIds.Contains(i.WorkTaskId)).Select(i => i.WorkTaskId).Distinct().ToListAsync(cancellationToken)).ToHashSet();

        var touchedAnswerIds = oldTasks
            .Where(t => t.Status != WorkTaskStatus.Pending || t.IsArchived || taskIdsWithChecklist.Contains(t.Id)
                        || (t.BatchId.HasValue && commentedBatchIds.Contains(t.BatchId.Value)))
            .Select(t => t.SourceAuditAnswerId!.Value)
            .ToHashSet();
        var untouched = oldTasks.Where(t => !touchedAnswerIds.Contains(t.SourceAuditAnswerId!.Value)).ToList();
        if (untouched.Count == 0)
            return touchedAnswerIds;

        var untouchedIds = untouched.Select(t => t.Id).ToList();
        var staleNotifications = await _context.Notifications
            .Where(n => n.RelatedEntityType == NotificationEntityType.Task && untouchedIds.Contains(n.RelatedEntityId))
            .ToListAsync(cancellationToken);

        _context.Notifications.RemoveRange(staleNotifications);
        _context.WorkTasks.RemoveRange(untouched);
        await _context.SaveChangesAsync(cancellationToken);
        return touchedAnswerIds;
    }

    /// <summary>New photos + (revisit only) the existing photos kept — what the photo rules count.</summary>
    private static int PhotoCount(SubmitAuditAnswerDto dto) => dto.PhotoUrls.Count + dto.KeepAttachmentIds.Count;

    /// <summary>"سلبية" لسؤال YesNo = إجابة لا، ولسؤال Count = عدد أكبر من صفر (2026-09-19) —
    /// نقطة واحدة يتحسب فيها الفرق ده، بيستخدمها كل من فاليديشن الصورة الإجبارية، منطق فتح
    /// التذكرة، وAuditAnswer.IsChecked.</summary>
    private static bool IsNegativeAnswer(AuditQuestion question, SubmitAuditAnswerDto dto) =>
        question.QuestionType == QuestionType.Count
            ? (dto.CountValue ?? 0) > 0
            : !dto.IsChecked;

    private static string BuildTicketDescription(AuditQuestion question, SubmitAuditAnswerDto dto)
    {
        var baseText = question.QuestionType == QuestionType.Count
            ? $"{question.Text} — العدد: {dto.CountValue ?? 0}"
            : question.Text;

        return string.IsNullOrWhiteSpace(dto.Notes) ? baseText : $"{baseText} — {dto.Notes}";
    }
}
