using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Questions — categories and questions for a selected AuditTemplate (ticket types
/// moved to TicketTypesController on 2026-10-02). Template *creation* itself lives in TemplatesController (a separate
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
    public async Task<IActionResult> CreateCategory(int templateId, string name, string? nameEn)
    {
        if (!string.IsNullOrWhiteSpace(name) && templateId > 0)
        {
            var order = await _context.AuditCategories.CountAsync(c => c.TemplateId == templateId);
            _context.AuditCategories.Add(new AuditCategory
            {
                TemplateId = templateId,
                Name = name.Trim(),
                NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(),
                Order = order
            });
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        return RedirectToAction(nameof(Index), new { templateId });
    }

    /// <summary>
    /// Rename an existing category (2026-09-19) — a category only has a Name (no IsActive, no
    /// other editable field on the entity), so this is a simple inline rename directly in
    /// Questions/Index rather than a separate Edit page, unlike EditQuestion below.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCategory(int templateId, int categoryId, string name, string? nameEn)
    {
        var category = await _context.AuditCategories.FirstOrDefaultAsync(c => c.Id == categoryId);
        if (category is null)
            return NotFound();

        if (!string.IsNullOrWhiteSpace(name))
        {
            category.Name = name.Trim();
            category.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
            await _context.SaveChangesAsync(CancellationToken.None);
        }

        return RedirectToAction(nameof(Index), new { templateId });
    }

    /// <summary>
    /// 2026-09-19: gained isCountQuestion/pointsPerUnit/maxDeduction — a Count question deducts
    /// points instead of contributing to the weighted-achievement ratio (see SubmitAuditCommandHandler);
    /// since 2026-10-09 its Weight is what a count of 1 deducts (CountQuestionScoring, CountSettingsError). There is no "edit an existing question" action
    /// anywhere in this app yet (only create) — a Count question's type/points can't be changed
    /// after creation without a direct DB edit; flagged, not built, since it's a separate feature
    /// from adding the Count type itself.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateQuestion(
        int templateId, int categoryId, string text, string? textEn, decimal weight,
        bool requiresPhotoOnNegative, bool isTicketTrigger, int? defaultTicketTypeId, bool isTaskTrigger,
        bool isCountQuestion, decimal? pointsPerUnit, decimal? maxDeduction,
        SeverityLevel? defaultSeverity)
    {
        var vm = await LoadQuestionsViewModelAsync(templateId);

        if (string.IsNullOrWhiteSpace(text))
        {
            vm.ErrorMessages.Add(UiText.T("نص السؤال مطلوب."));
            return View(nameof(Index), vm);
        }

        if (isTicketTrigger && isTaskTrigger)
        {
            vm.ErrorMessages.Add(UiText.T("السؤال يا يفتح تذكرة يا يفتح مهمة لمدير الفرع — مش الاتنين."));
            return View(nameof(Index), vm);
        }

        if (isTicketTrigger && defaultTicketTypeId is null)
        {
            vm.ErrorMessages.Add(UiText.T("لازم تختار نوع التذكرة لو السؤال هيفتح تذكرة تلقائي."));
            return View(nameof(Index), vm);
        }

        // 2026-10-02: نوع موقوف ما ينفعش يتختار لسؤال جديد (TicketTypesController.ToggleActive).
        if (isTicketTrigger && !await _context.TicketTypes.AnyAsync(t => t.Id == defaultTicketTypeId && t.IsActive))
        {
            vm.ErrorMessages.Add(UiText.T("نوع التذكرة المختار غير موجود أو موقوف."));
            return View(nameof(Index), vm);
        }

        var questionType = isCountQuestion ? QuestionType.Count : QuestionType.YesNo;

        if (questionType == QuestionType.Count)
        {
            if (!pointsPerUnit.HasValue || pointsPerUnit.Value <= 0)
            {
                vm.ErrorMessages.Add(UiText.T("لازم تحدد نقاط الخصم لكل وحدة لسؤال من نوع عدّاد."));
                return View(nameof(Index), vm);
            }

            if (!maxDeduction.HasValue || maxDeduction.Value <= 0)
            {
                vm.ErrorMessages.Add(UiText.T("لازم تحدد الحد الأقصى للخصم لسؤال من نوع عدّاد."));
                return View(nameof(Index), vm);
            }

            var countError = CountSettingsError(weight <= 0 ? 1 : weight, pointsPerUnit.Value, maxDeduction.Value);
            if (countError is not null)
            {
                vm.ErrorMessages.Add(countError);
                return View(nameof(Index), vm);
            }
        }

        var order = await _context.AuditQuestions.CountAsync(q => q.CategoryId == categoryId);

        _context.AuditQuestions.Add(new AuditQuestion
        {
            CategoryId = categoryId,
            Text = text.Trim(),
            TextEn = string.IsNullOrWhiteSpace(textEn) ? null : textEn.Trim(),
            Weight = weight <= 0 ? 1 : weight,
            Order = order,
            RequiresPhotoOnNegative = requiresPhotoOnNegative,
            IsTicketTrigger = isTicketTrigger,
            IsTaskTrigger = isTaskTrigger && !isTicketTrigger,
            DefaultTicketTypeId = isTicketTrigger ? defaultTicketTypeId : null,
            DefaultSeverity = defaultSeverity, // مستقل عن isTicketTrigger — خطورة السؤال نفسه، بتتحفظ دايمًا
            QuestionType = questionType,
            PointsPerUnit = questionType == QuestionType.Count ? pointsPerUnit : null,
            MaxDeduction = questionType == QuestionType.Count ? maxDeduction : null
        });

        await _context.SaveChangesAsync(CancellationToken.None);
        return RedirectToAction(nameof(Index), new { templateId });
    }

    /// <summary>2026-09-19: edit an existing question — same field set as CreateQuestion
    /// (including the Count fields), loaded from and saved back onto the existing row instead of
    /// creating a new one. Category is fixed (not changeable here — see
    /// QuestionEditViewModel's doc comment).</summary>
    [HttpGet]
    public async Task<IActionResult> EditQuestion(int questionId)
    {
        var question = await _context.AuditQuestions
            .Include(q => q.Category)
            .FirstOrDefaultAsync(q => q.Id == questionId);

        if (question is null)
            return NotFound();

        var vm = await LoadQuestionEditViewModelAsync(question);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateQuestion(
        int questionId, int categoryId, string text, string? textEn, decimal weight,
        bool requiresPhotoOnNegative, bool isTicketTrigger, int? defaultTicketTypeId, bool isTaskTrigger,
        bool isCountQuestion, decimal? pointsPerUnit, decimal? maxDeduction,
        SeverityLevel? defaultSeverity)
    {
        var question = await _context.AuditQuestions
            .Include(q => q.Category)
            .FirstOrDefaultAsync(q => q.Id == questionId);

        if (question is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(text))
        {
            var vm = await LoadQuestionEditViewModelAsync(question);
            vm.ErrorMessages.Add(UiText.T("نص السؤال مطلوب."));
            return View(nameof(EditQuestion), vm);
        }

        if (isTicketTrigger && isTaskTrigger)
        {
            var vm = await LoadQuestionEditViewModelAsync(question);
            vm.ErrorMessages.Add(UiText.T("السؤال يا يفتح تذكرة يا يفتح مهمة لمدير الفرع — مش الاتنين."));
            return View(nameof(EditQuestion), vm);
        }

        if (isTicketTrigger && defaultTicketTypeId is null)
        {
            var vm = await LoadQuestionEditViewModelAsync(question);
            vm.ErrorMessages.Add(UiText.T("لازم تختار نوع التذكرة لو السؤال هيفتح تذكرة تلقائي."));
            return View(nameof(EditQuestion), vm);
        }

        // 2026-10-02: نوع موقوف مقبول بس لو هو نفس النوع الحالي للسؤال (ما بيتشالش منه غصب).
        if (isTicketTrigger && defaultTicketTypeId != question.DefaultTicketTypeId
            && !await _context.TicketTypes.AnyAsync(t => t.Id == defaultTicketTypeId && t.IsActive))
        {
            var vm = await LoadQuestionEditViewModelAsync(question);
            vm.ErrorMessages.Add(UiText.T("نوع التذكرة المختار غير موجود أو موقوف."));
            return View(nameof(EditQuestion), vm);
        }

        var questionType = isCountQuestion ? QuestionType.Count : QuestionType.YesNo;

        if (questionType == QuestionType.Count)
        {
            if (!pointsPerUnit.HasValue || pointsPerUnit.Value <= 0)
            {
                var vm = await LoadQuestionEditViewModelAsync(question);
                vm.ErrorMessages.Add(UiText.T("لازم تحدد نقاط الخصم لكل وحدة لسؤال من نوع عدّاد."));
                return View(nameof(EditQuestion), vm);
            }

            if (!maxDeduction.HasValue || maxDeduction.Value <= 0)
            {
                var vm = await LoadQuestionEditViewModelAsync(question);
                vm.ErrorMessages.Add(UiText.T("لازم تحدد الحد الأقصى للخصم لسؤال من نوع عدّاد."));
                return View(nameof(EditQuestion), vm);
            }

            var countError = CountSettingsError(weight <= 0 ? 1 : weight, pointsPerUnit.Value, maxDeduction.Value);
            if (countError is not null)
            {
                var vm = await LoadQuestionEditViewModelAsync(question);
                vm.ErrorMessages.Add(countError);
                return View(nameof(EditQuestion), vm);
            }
        }

        // 2026-09-19: نقل السؤال لتصنيف تاني — لازم التصنيف الجديد يكون في نفس القالب (نقله لقالب
        // تاني كان هيغيّر أسئلة استبيان مختلف تمامًا، ومش ده المطلوب).
        if (categoryId != question.CategoryId)
        {
            var targetCategory = await _context.AuditCategories.FirstOrDefaultAsync(c => c.Id == categoryId);
            if (targetCategory is null || targetCategory.TemplateId != question.Category.TemplateId)
            {
                var vm = await LoadQuestionEditViewModelAsync(question);
                vm.ErrorMessages.Add(UiText.T("التصنيف المختار غير صالح — لازم يكون من نفس القالب."));
                return View(nameof(EditQuestion), vm);
            }

            // يروح آخر ترتيب في التصنيف الجديد (نفس قاعدة CreateQuestion)
            question.Order = await _context.AuditQuestions.CountAsync(q => q.CategoryId == categoryId);
            question.CategoryId = categoryId;
        }

        question.Text = text.Trim();
        question.TextEn = string.IsNullOrWhiteSpace(textEn) ? null : textEn.Trim();
        question.Weight = weight <= 0 ? 1 : weight;
        question.RequiresPhotoOnNegative = requiresPhotoOnNegative;
        question.IsTicketTrigger = isTicketTrigger;
        question.IsTaskTrigger = isTaskTrigger && !isTicketTrigger;
        question.DefaultTicketTypeId = isTicketTrigger ? defaultTicketTypeId : null;
        question.DefaultSeverity = defaultSeverity; // مستقل عن isTicketTrigger — بيتحفظ دايمًا
        question.QuestionType = questionType;
        question.PointsPerUnit = questionType == QuestionType.Count ? pointsPerUnit : null;
        question.MaxDeduction = questionType == QuestionType.Count ? maxDeduction : null;

        await _context.SaveChangesAsync(CancellationToken.None);

        // question.Category لسه بيشاور على التصنيف القديم لو اتنقل (الـ navigation ما اتحدثتش) —
        // TemplateId واحد في الحالتين لأن النقل مقصور على نفس القالب.
        return RedirectToAction(nameof(Index), new { templateId = question.Category.TemplateId });
    }

    /// <summary>
    /// 2026-09-19: حذف ناعم (soft delete) — بيقلب IsActive لـ false بس، مش DELETE حقيقي، لأن
    /// AuditAnswer القديمة بتشاور على السؤال ده (FK) وتقارير الزيارات القديمة لازم تفضل تعرضه.
    /// السؤال بيختفي من قائمة القالب ومن أي استبيان جديد (LoadQuestionsViewModelAsync
    /// وAuditsController.Create وSubmitAuditCommandHandler بيفلتروا على IsActive أصلًا)، لكن
    /// AuditsController.Details/Report بيقروا الإجابات بدون فلتر IsActive فالقديم يفضل ظاهر.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuestion(int questionId)
    {
        var question = await _context.AuditQuestions
            .Include(q => q.Category)
            .FirstOrDefaultAsync(q => q.Id == questionId);

        if (question is null)
            return NotFound();

        question.IsActive = false;
        await _context.SaveChangesAsync(CancellationToken.None);
        return RedirectToAction(nameof(Index), new { templateId = question.Category.TemplateId });
    }

    /// <summary>
    /// 2026-10-02: «نسخ / نقل» a question into a category of any active template (the same one too).
    /// Copy = a new question with every property; the original is untouched.
    /// Move = if nobody ever answered it, just change CategoryId; if it has answers, copy it and
    /// soft-delete the original (IsActive = false), because the audit report and PDF group and order
    /// answers through answer.Question.Category — changing an answered question's category would
    /// silently regroup old reports. Old reports keep pointing at the original row (Q-number too).
    /// TicketType is global (not template-scoped), so DefaultTicketTypeId is copied as-is.
    /// Everything is committed by one SaveChangesAsync = one database transaction.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TransferQuestion(int questionId, string mode, int targetCategoryId)
    {
        var question = await _context.AuditQuestions
            .Include(q => q.Category)
            .FirstOrDefaultAsync(q => q.Id == questionId && q.IsActive);
        if (question is null)
            return NotFound();

        var sourceTemplateId = question.Category.TemplateId;
        var back = RedirectToAction(nameof(Index), new { templateId = sourceTemplateId });

        if (mode is not (TransferCopy or TransferMove))
            return TransferError(back, UiText.T("اختار نسخ أو نقل."));

        var target = await _context.AuditCategories.NotRetired()
            .FirstOrDefaultAsync(c => c.Id == targetCategoryId && c.Template.IsActive);
        if (target is null)
            return TransferError(back, UiText.T("التصنيف المختار غير موجود أو قالبه محذوف."));

        if (mode == TransferMove && target.Id == question.CategoryId)
            return TransferError(back, UiText.T("السؤال موجود بالفعل في التصنيف ده."));

        var order = await NextQuestionOrderAsync(target.Id);
        AuditQuestion? copy = null;
        string message;

        if (mode == TransferCopy)
        {
            copy = CloneQuestion(question, target, order);
            message = "تم نسخ السؤال {0} — النسخة الجديدة رقمها {1}.";
        }
        else if (await _context.AuditAnswers.AnyAsync(a => a.QuestionId == question.Id))
        {
            // عليه إجابات: نسخة جديدة في المكان الجديد، والأصل يتقفل (حذف ناعم) عشان التقارير القديمة.
            copy = CloneQuestion(question, target, order);
            question.IsActive = false;
            message = "تم نقل السؤال {0}. عليه إجابات في تدقيقات سابقة، فاتعمل نسخة جديدة رقمها {1} واتقفل الأصل — التقارير القديمة زي ما هي.";
        }
        else
        {
            question.CategoryId = target.Id;
            question.Order = order;
            message = "تم نقل السؤال {0}.";
        }

        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T(message, question.Reference, copy?.Reference ?? string.Empty);
        return back;
    }

    /// <summary>
    /// 2026-10-02: «نسخ / نقل» a whole category into another active template (copy may also target
    /// the same template). The new category goes last (Order) in the target.
    /// Copy = a new category (Name/NameEn) with a copy of every ACTIVE question, same order.
    /// Move = if nothing references the category yet (no answered question, no AuditCategoryScore),
    /// it is simply re-parented (TemplateId + Order). Otherwise a new category is created in the
    /// target: answered questions are copied there and soft-deleted at the source, unanswered ones
    /// are moved there as-is. The source category itself is never re-parented in that case — old
    /// reports order their rows by Category.Order and read its name — so it stays in the source
    /// template holding only inactive questions, and AuditRules.NotRetired hides it from the list.
    /// One SaveChangesAsync = one database transaction.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TransferCategory(int categoryId, string mode, int targetTemplateId)
    {
        var category = await _context.AuditCategories
            .Include(c => c.Questions)
            .FirstOrDefaultAsync(c => c.Id == categoryId);
        if (category is null)
            return NotFound();

        var back = RedirectToAction(nameof(Index), new { templateId = category.TemplateId });

        if (mode is not (TransferCopy or TransferMove))
            return TransferError(back, UiText.T("اختار نسخ أو نقل."));

        if (!await _context.AuditTemplates.AnyAsync(t => t.Id == targetTemplateId && t.IsActive))
            return TransferError(back, UiText.T("القالب المختار غير موجود أو محذوف."));

        if (mode == TransferMove && targetTemplateId == category.TemplateId)
            return TransferError(back, UiText.T("التصنيف موجود بالفعل في القالب ده."));

        var categoryOrder = await _context.AuditCategories
            .Where(c => c.TemplateId == targetTemplateId)
            .MaxAsync(c => (int?)c.Order) + 1 ?? 0;
        var activeQuestions = category.Questions.Where(q => q.IsActive).OrderBy(q => q.Order).ThenBy(q => q.Id).ToList();
        string message;

        if (mode == TransferCopy)
        {
            var copy = NewCategoryLike(category, targetTemplateId, categoryOrder);
            for (var i = 0; i < activeQuestions.Count; i++)
                CloneQuestion(activeQuestions[i], copy, i);
            message = "تم نسخ التصنيف ({0} سؤال).";
        }
        else
        {
            var questionIds = category.Questions.Select(q => q.Id).ToList();
            var answeredIds = (await _context.AuditAnswers
                .Where(a => questionIds.Contains(a.QuestionId))
                .Select(a => a.QuestionId).Distinct()
                .ToListAsync()).ToHashSet();
            var hasHistory = answeredIds.Count > 0
                || await _context.AuditCategoryScores.AnyAsync(s => s.CategoryId == category.Id);

            if (!hasHistory)
            {
                // مفيش تقرير بيشاور عليه — ينتقل زي ما هو.
                category.TemplateId = targetTemplateId;
                category.Order = categoryOrder;
                message = "تم نقل التصنيف ({0} سؤال).";
            }
            else
            {
                var copy = NewCategoryLike(category, targetTemplateId, categoryOrder);
                for (var i = 0; i < activeQuestions.Count; i++)
                {
                    var q = activeQuestions[i];
                    if (answeredIds.Contains(q.Id))
                    {
                        CloneQuestion(q, copy, i);
                        q.IsActive = false;
                    }
                    else
                    {
                        q.Category = copy;
                        q.Order = i;
                    }
                }
                message = "تم نقل التصنيف ({0} سؤال). الأسئلة اللي عليها إجابات اتنقلت كنسخ جديدة واتقفل الأصل — التقارير القديمة زي ما هي.";
            }
        }

        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T(message, activeQuestions.Count);
        return back;
    }

    /// <summary>2026-10-09: a Count question's weight is what count 1 deducts (CountQuestionScoring),
    /// so count 2 must never deduct less: U × 2 ≥ W, and W ≤ M (count 2 is capped at M). Null = valid.</summary>
    private static string? CountSettingsError(decimal weight, decimal pointsPerUnit, decimal maxDeduction)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (!CountQuestionScoring.SecondUnitCoversFirst(weight, pointsPerUnit))
            return UiText.T("سؤال العدّاد: الخصم لكل وحدة × 2 لازم يكون أكبر من أو يساوي الوزن، عشان العدد 2 مايخصمش أقل من العدد 1. الوزن {0} محتاج خصم لكل وحدة {1} على الأقل.",
                weight.ToString("0.##", inv), (weight / 2).ToString("0.##", inv));
        if (!CountQuestionScoring.FirstUnitWithinCap(weight, maxDeduction))
            return UiText.T("سؤال العدّاد: الوزن (خصم العدد 1) مينفعش يكون أكبر من الحد الأقصى للخصم ({0}).",
                maxDeduction.ToString("0.##", inv));
        return null;
    }

    private const string TransferCopy = "copy";
    private const string TransferMove = "move";

    private IActionResult TransferError(IActionResult back, string message)
    {
        TempData["ToastError"] = message;
        return back;
    }

    private async Task<int> NextQuestionOrderAsync(int categoryId) =>
        await _context.AuditQuestions.Where(q => q.CategoryId == categoryId).MaxAsync(q => (int?)q.Order) + 1 ?? 0;

    private AuditCategory NewCategoryLike(AuditCategory source, int templateId, int order)
    {
        var category = new AuditCategory { TemplateId = templateId, Name = source.Name, NameEn = source.NameEn, Order = order };
        _context.AuditCategories.Add(category);
        return category;
    }

    /// <summary>A new, active question with every property of <paramref name="source"/> (not its
    /// answers), added to <paramref name="target"/> — tracked, saved by the caller.</summary>
    private AuditQuestion CloneQuestion(AuditQuestion source, AuditCategory target, int order)
    {
        var copy = new AuditQuestion
        {
            Category = target,
            Order = order,
            Text = source.Text,
            TextEn = source.TextEn,
            Weight = source.Weight,
            QuestionType = source.QuestionType,
            PointsPerUnit = source.PointsPerUnit,
            MaxDeduction = source.MaxDeduction,
            IsTicketTrigger = source.IsTicketTrigger,
            IsTaskTrigger = source.IsTaskTrigger,
            DefaultTicketTypeId = source.DefaultTicketTypeId,
            DefaultSeverity = source.DefaultSeverity,
            RequiresPhotoOnNegative = source.RequiresPhotoOnNegative,
            IsActive = true
        };
        _context.AuditQuestions.Add(copy);
        return copy;
    }

    /// <summary>Active templates with their listed categories, for the «نسخ / نقل» modal.</summary>
    private async Task<List<TransferTemplateOption>> LoadTransferTargetsAsync()
    {
        var categories = await _context.AuditCategories.NotRetired()
            .Where(c => c.Template.IsActive)
            .OrderBy(c => c.Order).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.TemplateId, c.Name, c.NameEn })
            .ToListAsync();
        var templates = await _context.AuditTemplates
            .Where(t => t.IsActive)
            .OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.NameEn })
            .ToListAsync();
        return templates.Select(t => new TransferTemplateOption
        {
            Id = t.Id,
            Name = UiLanguage.Pick(t.Name, t.NameEn),
            Categories = categories.Where(c => c.TemplateId == t.Id)
                .Select(c => new TransferCategoryOption { Id = c.Id, Name = UiLanguage.Pick(c.Name, c.NameEn) })
                .ToList()
        }).ToList();
    }

    private async Task<QuestionEditViewModel> LoadQuestionEditViewModelAsync(AuditQuestion question)
    {
        return new QuestionEditViewModel
        {
            QuestionId = question.Id,
            TemplateId = question.Category.TemplateId,
            CategoryId = question.CategoryId,
            CategoryName = UiLanguage.Pick(question.Category.Name, question.Category.NameEn),
            Categories = await _context.AuditCategories.NotRetired()
                .Where(c => c.TemplateId == question.Category.TemplateId)
                .OrderBy(c => c.Order).ToListAsync(),
            DefaultSeverity = question.DefaultSeverity,
            Text = question.Text,
            TextEn = question.TextEn,
            Weight = question.Weight,
            RequiresPhotoOnNegative = question.RequiresPhotoOnNegative,
            IsTicketTrigger = question.IsTicketTrigger,
            IsTaskTrigger = question.IsTaskTrigger,
            DefaultTicketTypeId = question.DefaultTicketTypeId,
            IsCountQuestion = question.QuestionType == QuestionType.Count,
            PointsPerUnit = question.PointsPerUnit,
            MaxDeduction = question.MaxDeduction,
            // النشطة + النوع الحالي للسؤال حتى لو اتوقف، عشان الحفظ ما يشيلهوش (بيتعلّم "غير نشط" في الـ view).
            TicketTypes = await _context.TicketTypes.Where(t => t.IsActive || t.Id == question.DefaultTicketTypeId).OrderBy(t => t.Name).ToListAsync(),
            TransferTargets = await LoadTransferTargetsAsync()
        };
    }

    private async Task<QuestionsViewModel> LoadQuestionsViewModelAsync(int templateId)
    {
        var vm = new QuestionsViewModel
        {
            Templates = await _context.AuditTemplates.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync(),
            TicketTypes = await _context.TicketTypes.Where(t => t.IsActive).OrderBy(t => t.Name).ToListAsync()
        };

        vm.SelectedTemplateId = templateId > 0 ? templateId : vm.Templates.FirstOrDefault()?.Id ?? 0;

        // 2026-10-02: NotRetired — a category a move left behind (only inactive, answered questions) is hidden.
        vm.Categories = await _context.AuditCategories.NotRetired()
            .Include(c => c.Questions).ThenInclude(q => q.DefaultTicketType)
            .Where(c => c.TemplateId == vm.SelectedTemplateId)
            .OrderBy(c => c.Order)
            .Select(c => new CategoryViewModel
            {
                Id = c.Id,
                Name = c.Name,
                NameEn = c.NameEn,
                Questions = c.Questions.Where(q => q.IsActive).OrderBy(q => q.Order).Select(q => new QuestionRowViewModel
                {
                    Id = q.Id,
                    Text = q.Text,
                    TextEn = q.TextEn,
                    Weight = q.Weight,
                    IsTicketTrigger = q.IsTicketTrigger,
                    IsTaskTrigger = q.IsTaskTrigger,
                    TicketTypeName = q.DefaultTicketType != null ? (UiLanguage.IsEnglish && q.DefaultTicketType.NameEn != null ? q.DefaultTicketType.NameEn : q.DefaultTicketType.Name) : null,
                    RequiresPhotoOnNegative = q.RequiresPhotoOnNegative,
                    DefaultSeverity = q.DefaultSeverity,
                    QuestionType = q.QuestionType.ToString(),
                    PointsPerUnit = q.PointsPerUnit,
                    MaxDeduction = q.MaxDeduction
                }).ToList()
            })
            .ToListAsync();

        vm.TransferTargets = await LoadTransferTargetsAsync();
        return vm;
    }
}
