using System.Text.Json;
using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Filters;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-02: Employee Assessments — the exam question bank («بنك الأسئلة», mockup 1): categories
/// (create / rename / link to an audit category / deactivate) and the question table with filters.
/// v2 (same day): questions are a stem + 1..n PARTS edited on their own page («تعديل سؤال», mockup 8 —
/// Create / Edit / Save / Preview): part type, points (step 0.5), answer key per type, rubric items for
/// written parts, red-line flag, skill type, image. QualityManager-tier only.
/// Soft delete only: deactivating a question/category only removes it from FUTURE attempts — old
/// attempts read their own snapshot, so edits never change an old result.
/// </summary>
[Authorize(Policy = Policies.ManageAssessments)]
public class AssessmentQuestionsController : Controller
{
    public const long MaxImageBytes = 5L * 1024 * 1024;
    private const int MaxOptions = 8;
    private const int MaxParts = 10;
    private const int MaxRubricItems = 10;
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif" };

    private readonly IApplicationDbContext _context;
    private readonly IFileStorageService _fileStorage;

    public AssessmentQuestionsController(IApplicationDbContext context, IFileStorageService fileStorage)
    {
        _context = context;
        _fileStorage = fileStorage;
    }

    // ------------------------------------------------------------------ bank

    [HttpGet]
    public async Task<IActionResult> Index(int? categoryId, string? type, string? q, bool inactive = false)
    {
        var vm = new AssessmentBankViewModel
        {
            CategoryId = categoryId,
            Type = type is "choice" or "tf" or "numeric" or "written" or "composite" or "image" ? type : "all",
            Search = q?.Trim(),
            ShowInactive = inactive
        };
        vm.Categories = await CategoryRowsAsync();
        vm.TotalActiveQuestions = vm.Categories.Where(c => c.IsActive).Sum(c => c.ActiveQuestionCount);

        var query = _context.AssessmentQuestions.Where(x => x.IsActive != inactive);
        if (categoryId is int cid) query = query.Where(x => x.CategoryId == cid);
        query = vm.Type switch
        {
            "choice" => query.Where(x => x.Parts.Count == 1 && x.Parts.All(p => p.Type == AssessmentPartType.SingleChoice || p.Type == AssessmentPartType.MultipleChoice)),
            "tf" => query.Where(x => x.Parts.Any() && x.Parts.All(p => p.Type == AssessmentPartType.TrueFalse)),
            "numeric" => query.Where(x => x.Parts.Any() && x.Parts.All(p => p.Type == AssessmentPartType.Numeric)),
            "written" => query.Where(x => x.Parts.Any() && x.Parts.All(p => p.Type == AssessmentPartType.Written)),
            "composite" => query.Where(x => x.Parts.Any(p => p.Type == AssessmentPartType.ChoiceWithJustification)
                || (x.Parts.Count > 1 && x.Parts.Select(p => p.Type).Distinct().Count() > 1)),
            "image" => query.Where(x => x.ImagePath != null),
            _ => query
        };
        if (!string.IsNullOrEmpty(vm.Search))
        {
            var s = vm.Search;
            // "A201" / "201" finds the question by its number too.
            var idSearch = int.TryParse(s.TrimStart('A', 'a', 'Q', 'q', '-'), out var parsed) ? parsed : -1;
            query = query.Where(x => x.Stem.Contains(s) || (x.StemEn != null && x.StemEn.Contains(s)) || x.Id == idSearch
                || x.Parts.Any(p => p.Prompt != null && p.Prompt.Contains(s)));
        }

        var rows = await query
            .OrderByDescending(x => x.Id)
            .Select(x => new
            {
                x.Id,
                x.Stem,
                x.StemEn,
                x.Points,
                x.SkillType,
                x.CategoryId,
                x.IsActive,
                HasImage = x.ImagePath != null,
                Types = x.Parts.OrderBy(p => p.Order).Select(p => p.Type).ToList(),
                HasRedLine = x.Parts.Any(p => p.IsRedLine),
                CategoryName = UiLanguage.IsEnglish && x.Category.NameEn != null ? x.Category.NameEn : x.Category.Name
            })
            .AsSplitQuery()
            .ToListAsync();
        var ids = rows.Select(r => r.Id).ToList();

        // Rate from the snapshots of GRADED attempts: % of the points earned on answered parts.
        var rates = ids.Count == 0
            ? new Dictionary<int, (decimal Points, decimal Awarded)>()
            : (await _context.AssessmentAttemptParts
                .Where(p => ids.Contains(p.AttemptQuestion.SourceQuestionId) && p.AwardedPoints != null
                    && (p.AttemptQuestion.Attempt.Status == AssessmentAttemptStatus.Graded || p.AttemptQuestion.Attempt.Status == AssessmentAttemptStatus.Released)
                    && (p.Options.Any(o => o.IsSelected) || p.NumericValue != null || p.WrittenText != null))
                .GroupBy(p => p.AttemptQuestion.SourceQuestionId)
                .Select(g => new { g.Key, Points = g.Sum(p => p.Points), Awarded = g.Sum(p => p.AwardedPoints ?? 0) })
                .ToListAsync())
                .ToDictionary(x => x.Key, x => (x.Points, x.Awarded));

        // Exams (not archived) using each question: fixed picks + rules on its category at its points.
        var fixedLinks = await _context.AssessmentFixedQuestions
            .Where(f => ids.Contains(f.QuestionId) && f.Assessment.Status != AssessmentStatus.Archived)
            .Select(f => new { f.QuestionId, f.AssessmentId })
            .ToListAsync();
        var ruleLinks = await _context.AssessmentCategoryRules
            .Where(r => r.Assessment.Status != AssessmentStatus.Archived)
            .Select(r => new { r.CategoryId, r.QuestionPoints, r.AssessmentId })
            .ToListAsync();
        var fixedByQuestion = fixedLinks.GroupBy(f => f.QuestionId).ToDictionary(g => g.Key, g => g.Select(x => x.AssessmentId).ToHashSet());

        vm.Questions = rows.Select(r =>
        {
            var exams = new HashSet<int>(fixedByQuestion.GetValueOrDefault(r.Id) ?? new HashSet<int>());
            if (r.IsActive) exams.UnionWith(ruleLinks.Where(l => l.CategoryId == r.CategoryId && l.QuestionPoints == r.Points).Select(l => l.AssessmentId));
            rates.TryGetValue(r.Id, out var rate);
            return new AssessmentQuestionRow
            {
                Id = r.Id,
                Text = UiLanguage.Pick(r.Stem, r.StemEn),
                Kind = AssessmentScoring.KindOf(r.Types),
                PartCount = r.Types.Count,
                Points = r.Points,
                HasRedLine = r.HasRedLine,
                SkillType = r.SkillType,
                CategoryName = r.CategoryName,
                HasImage = r.HasImage,
                IsActive = r.IsActive,
                CorrectRate = rate.Points == 0 ? null : Math.Round(rate.Awarded * 100m / rate.Points, 0, MidpointRounding.AwayFromZero),
                ExamCount = exams.Count
            };
        }).ToList();

        vm.AuditCategoryNames = await _context.AuditCategories.Select(c => c.Name).Distinct().OrderBy(n => n).ToListAsync();
        return View(vm);
    }

    // ------------------------------------------------------------------ categories

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCategory(string? name, string? nameEn, string? relatedAuditCategoryName)
    {
        var error = ValidateCategoryName(name);
        if (error is null && await _context.AssessmentCategories.AnyAsync(c => c.Name == name!.Trim()))
            error = UiText.T("فيه تصنيف بنفس الاسم.");
        if (error is not null)
        {
            TempData["ToastError"] = error;
            return RedirectToAction(nameof(Index));
        }

        var maxOrder = await _context.AssessmentCategories.MaxAsync(c => (int?)c.Order) ?? 0;
        var category = new AssessmentCategory
        {
            Name = name!.Trim(),
            NameEn = Clean(nameEn, 200),
            RelatedAuditCategoryName = Clean(relatedAuditCategoryName, 200),
            Order = maxOrder + 1
        };
        _context.AssessmentCategories.Add(category);
        await _context.SaveChangesAsync();

        TempData["ToastSuccess"] = UiText.T("تم إضافة التصنيف.");
        return RedirectToAction(nameof(Index), new { categoryId = category.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCategory(int id, string? name, string? nameEn, string? relatedAuditCategoryName)
    {
        var category = await _context.AssessmentCategories.FirstOrDefaultAsync(c => c.Id == id);
        if (category is null)
            return NotFound();

        var error = ValidateCategoryName(name);
        if (error is null && await _context.AssessmentCategories.AnyAsync(c => c.Id != id && c.Name == name!.Trim()))
            error = UiText.T("فيه تصنيف بنفس الاسم.");
        if (error is not null)
        {
            TempData["ToastError"] = error;
            return RedirectToAction(nameof(Index), new { categoryId = id });
        }

        // Old attempts keep their own category-name snapshot, so a rename never changes old results.
        category.Name = name!.Trim();
        category.NameEn = Clean(nameEn, 200);
        category.RelatedAuditCategoryName = Clean(relatedAuditCategoryName, 200);
        category.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["ToastSuccess"] = UiText.T("تم حفظ التصنيف.");
        return RedirectToAction(nameof(Index), new { categoryId = id });
    }

    /// <summary>Deactivate / reactivate (soft). An inactive category's questions are never drawn.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleCategory(int id)
    {
        var category = await _context.AssessmentCategories.FirstOrDefaultAsync(c => c.Id == id);
        if (category is null)
            return NotFound();

        category.IsActive = !category.IsActive;
        category.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["ToastSuccess"] = category.IsActive ? UiText.T("تم تفعيل التصنيف.") : UiText.T("تم إيقاف التصنيف — أسئلته مش هتدخل في أي امتحان جديد.");
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ editor (v2, mockup 8)

    [HttpGet]
    public async Task<IActionResult> Create(int? categoryId, string? returnUrl)
    {
        var vm = new AssessmentQuestionEditorViewModel
        {
            ReturnUrl = LocalOrNull(returnUrl),
            Parts = new List<AssessmentPartInput>
            {
                new()
                {
                    Type = AssessmentPartType.SingleChoice,
                    Points = 1,
                    Options = new() { new() { IsCorrect = true }, new(), new(), new() }
                }
            }
        };
        vm.Categories = await CategoryRowsAsync();
        vm.CategoryId = categoryId is int c && vm.Categories.Any(x => x.Id == c && x.IsActive) ? c : vm.Categories.FirstOrDefault(x => x.IsActive)?.Id ?? 0;
        return View("Editor", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, string? returnUrl)
    {
        var question = await _context.AssessmentQuestions.AsNoTracking()
            .Include(x => x.Parts).ThenInclude(p => p.Options)
            .Include(x => x.Parts).ThenInclude(p => p.RubricItems)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id);
        if (question is null)
            return NotFound();

        var vm = new AssessmentQuestionEditorViewModel
        {
            Id = question.Id,
            CategoryId = question.CategoryId,
            SkillType = question.SkillType,
            Stem = question.Stem,
            StemEn = question.StemEn,
            Explanation = question.Explanation,
            ExplanationEn = question.ExplanationEn,
            ImagePath = question.ImagePath,
            IsActive = question.IsActive,
            ReturnUrl = LocalOrNull(returnUrl),
            Parts = question.Parts.OrderBy(p => p.Order).ThenBy(p => p.Id).Select(p => new AssessmentPartInput
            {
                Type = p.Type,
                Prompt = p.Prompt,
                PromptEn = p.PromptEn,
                Points = p.Points,
                IsRedLine = p.IsRedLine,
                NumericAnswer = p.NumericAnswer,
                NumericTolerance = p.NumericTolerance,
                Unit = p.Unit,
                UnitEn = p.UnitEn,
                ModelAnswer = p.ModelAnswer,
                ModelAnswerEn = p.ModelAnswerEn,
                MaxChars = p.MaxChars,
                ChoicePoints = p.ChoicePoints,
                Options = p.Options.OrderBy(o => o.Order).ThenBy(o => o.Id)
                    .Select(o => new AssessmentOptionInput { Text = o.Text, TextEn = o.TextEn, IsCorrect = o.IsCorrect }).ToList(),
                Rubric = p.RubricItems.OrderBy(r => r.Order).ThenBy(r => r.Id)
                    .Select(r => new AssessmentRubricInput { Text = r.Text, TextEn = r.TextEn, Points = r.Points, ModelAnswer = r.ModelAnswer, ModelAnswerEn = r.ModelAnswerEn }).ToList()
            }).ToList()
        };
        vm.Categories = await CategoryRowsAsync();
        vm.AttemptCount = await _context.AssessmentAttemptQuestions.CountAsync(x => x.SourceQuestionId == id);
        return View("Editor", vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxImageBytes + 1024 * 1024)]
    [RequestSizeGuard(MaxImageBytes + 512 * 1024, "AssessmentQuestions", "Index")]
    public async Task<IActionResult> Save(AssessmentQuestionEditorViewModel editor, IFormFile? image)
    {
        AssessmentQuestion? question = null;
        if (editor.Id is int id)
        {
            question = await _context.AssessmentQuestions
                .Include(x => x.Parts).ThenInclude(p => p.Options)
                .Include(x => x.Parts).ThenInclude(p => p.RubricItems)
                .AsSplitQuery()
                .FirstOrDefaultAsync(x => x.Id == id);
            if (question is null)
                return NotFound();
        }

        var errors = new List<string>();
        var stem = editor.Stem?.Trim();
        if (string.IsNullOrWhiteSpace(stem)) errors.Add(UiText.T("نص السؤال / الموقف مطلوب."));
        else if (stem.Length > 4000) errors.Add(UiText.T("نص السؤال طويل جدًا (الحد الأقصى 4000 حرف)."));
        if (!Enum.IsDefined(editor.SkillType)) errors.Add(UiText.T("نوع المهارة غير صالح."));

        var category = await _context.AssessmentCategories.FirstOrDefaultAsync(c => c.Id == editor.CategoryId);
        if (category is null || (!category.IsActive && question?.CategoryId != category.Id))
            errors.Add(UiText.T("اختار تصنيف فعّال للسؤال."));

        var parts = ParseParts(editor.PartsJson, errors);
        var clean = errors.Count == 0 ? NormalizeParts(parts, errors) : parts;

        string? imageError = null;
        if (image is { Length: > 0 })
            imageError = await ValidateImageAsync(image);
        if (imageError is not null) errors.Add(imageError);

        if (errors.Count > 0)
        {
            editor.Parts = parts;
            editor.ImagePath = question?.ImagePath;
            editor.Categories = await CategoryRowsAsync();
            editor.ErrorMessages = errors;
            if (question is not null) editor.AttemptCount = await _context.AssessmentAttemptQuestions.CountAsync(x => x.SourceQuestionId == question.Id);
            return View("Editor", editor);
        }

        var isNew = question is null;
        question ??= new AssessmentQuestion();
        question.CategoryId = category!.Id;
        question.SkillType = editor.SkillType;
        question.Stem = stem!;
        question.StemEn = Clean(editor.StemEn, 4000);
        question.Explanation = Clean(editor.Explanation, 2000);
        question.ExplanationEn = Clean(editor.ExplanationEn, 2000);
        if (editor.RemoveImage) question.ImagePath = null;
        if (image is { Length: > 0 })
        {
            await using var stream = image.OpenReadStream();
            question.ImagePath = await _fileStorage.SaveAsync(stream, image.FileName, image.ContentType, HttpContext.RequestAborted);
        }

        // Parts are replaced as a set — attempts keep their own snapshot copies, so this is safe.
        if (!isNew)
        {
            _context.AssessmentQuestionParts.RemoveRange(question.Parts);
            question.Parts.Clear();
            question.UpdatedAt = DateTime.UtcNow;
        }
        for (var i = 0; i < clean.Count; i++)
        {
            var p = clean[i];
            var part = new AssessmentQuestionPart
            {
                Order = i,
                Label = clean.Count > 1 ? AssessmentLabels.StoredLetter(i) : null,
                Prompt = Clean(p.Prompt, 2000),
                PromptEn = Clean(p.PromptEn, 2000),
                Type = p.Type,
                Points = p.Points,
                IsRedLine = p.IsRedLine,
                NumericAnswer = p.Type == AssessmentPartType.Numeric ? p.NumericAnswer : null,
                NumericTolerance = p.Type == AssessmentPartType.Numeric ? p.NumericTolerance : 0,
                Unit = p.Type == AssessmentPartType.Numeric ? Clean(p.Unit, 50) : null,
                UnitEn = p.Type == AssessmentPartType.Numeric ? Clean(p.UnitEn, 50) : null,
                ModelAnswer = AssessmentScoring.HasRubric(p.Type) ? Clean(p.ModelAnswer, 4000) : null,
                ModelAnswerEn = AssessmentScoring.HasRubric(p.Type) ? Clean(p.ModelAnswerEn, 4000) : null,
                MaxChars = AssessmentScoring.HasRubric(p.Type) ? p.MaxChars : 3000,
                ChoicePoints = p.Type == AssessmentPartType.ChoiceWithJustification ? p.ChoicePoints : null
            };
            for (var j = 0; j < p.Options.Count; j++)
                part.Options.Add(new AssessmentOption { Text = p.Options[j].Text!, TextEn = p.Options[j].TextEn, IsCorrect = p.Options[j].IsCorrect, Order = j });
            for (var j = 0; j < p.Rubric.Count; j++)
                part.RubricItems.Add(new AssessmentRubricItem
                {
                    Order = j,
                    Text = p.Rubric[j].Text!,
                    TextEn = p.Rubric[j].TextEn,
                    Points = p.Rubric[j].Points,
                    ModelAnswer = p.Rubric[j].ModelAnswer,
                    ModelAnswerEn = p.Rubric[j].ModelAnswerEn
                });
            question.Parts.Add(part);
        }
        // Points = SUM of the parts — kept in sync here and nowhere else.
        question.Points = clean.Sum(p => p.Points);

        if (isNew) _context.AssessmentQuestions.Add(question);
        await _context.SaveChangesAsync();

        TempData["ToastSuccess"] = UiText.T("تم حفظ السؤال {0}.", question.Reference);
        var back = LocalOrNull(editor.ReturnUrl);
        return back is not null ? LocalRedirect(back) : RedirectToAction(nameof(Index), new { categoryId = question.CategoryId });
    }

    /// <summary>«معاينة»: the editor's CURRENT (unsaved) question rendered exactly as the taker sees it.
    /// No answer key in the page (same ExamViewModel as the real exam). Opened in a new tab.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxImageBytes + 1024 * 1024)]
    public async Task<IActionResult> Preview(AssessmentQuestionEditorViewModel editor)
    {
        var errors = new List<string>();
        var parts = ParseParts(editor.PartsJson, errors);
        var category = await _context.AssessmentCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == editor.CategoryId);
        string? image = null;
        if (editor.Id is int id && !editor.RemoveImage)
            image = await _context.AssessmentQuestions.Where(x => x.Id == id).Select(x => x.ImagePath).FirstOrDefaultAsync();

        var question = new AssessmentQuestion
        {
            Stem = editor.Stem?.Trim() ?? string.Empty,
            StemEn = editor.StemEn,
            ImagePath = image,
            Category = category ?? new AssessmentCategory { Name = string.Empty },
            Points = parts.Sum(p => Math.Max(0, p.Points))
        };
        var drawnParts = parts.Select((p, i) => new DrawnPart(
            new AssessmentQuestionPart
            {
                Label = parts.Count > 1 ? AssessmentLabels.StoredLetter(i) : null,
                Prompt = p.Prompt,
                PromptEn = p.PromptEn,
                Type = p.Type,
                Points = p.Points,
                IsRedLine = p.IsRedLine,
                Unit = p.Unit,
                UnitEn = p.UnitEn,
                MaxChars = p.MaxChars
            },
            (p.Type == AssessmentPartType.TrueFalse ? TrueFalseOptions(p.Options) : p.Options)
                .Select(o => new AssessmentOption { Text = o.Text ?? string.Empty, TextEn = o.TextEn }).ToList(),
            new List<AssessmentRubricItem>())).ToList();

        var section = new DrawSection(category is null ? string.Empty : category.Name, category?.NameEn, null, Array.Empty<int>(), Array.Empty<(int, int, decimal)>());
        var vm = AssessmentDraw.PreviewModel(UiText.T("معاينة سؤال"), new[] { section },
            new List<DrawnQuestion> { new(0, question, drawnParts) }, 0, 1, null);
        return View("~/Views/MyAssessments/Exam.cshtml", vm);
    }

    /// <summary>Deactivate / reactivate a question (soft). Removes it from future attempts only.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleQuestion(int id, string? returnUrl)
    {
        var question = await _context.AssessmentQuestions.FirstOrDefaultAsync(q => q.Id == id);
        if (question is null)
            return NotFound();

        question.IsActive = !question.IsActive;
        question.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        TempData["ToastSuccess"] = question.IsActive
            ? UiText.T("تم تفعيل السؤال {0}.", question.Reference)
            : UiText.T("تم إيقاف السؤال {0} — مش هيظهر في أي محاولة جديدة، والنتايج القديمة زي ما هي.", question.Reference);
        return LocalOrNull(returnUrl) is string back ? LocalRedirect(back) : RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ helpers

    private Task<List<AssessmentCategoryRow>> CategoryRowsAsync() =>
        _context.AssessmentCategories
            .OrderBy(c => c.Order).ThenBy(c => c.Name)
            .Select(c => new AssessmentCategoryRow
            {
                Id = c.Id,
                Name = c.Name,
                NameEn = c.NameEn,
                RelatedAuditCategoryName = c.RelatedAuditCategoryName,
                IsActive = c.IsActive,
                ActiveQuestionCount = c.Questions.Count(q => q.IsActive)
            })
            .ToListAsync();

    private static List<AssessmentPartInput> ParseParts(string? json, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add(UiText.T("السؤال محتاج جزء واحد على الأقل."));
            return new List<AssessmentPartInput>();
        }
        try
        {
            return JsonSerializer.Deserialize<List<AssessmentPartInput>>(json, AssessmentLabels.Json) ?? new List<AssessmentPartInput>();
        }
        catch (JsonException)
        {
            errors.Add(UiText.T("بيانات الأجزاء مش مفهومة — حدّث الصفحة وحاول تاني."));
            return new List<AssessmentPartInput>();
        }
    }

    /// <summary>The fixed «صح» / «خطأ» pair; only which one is correct comes from the editor.</summary>
    private static List<AssessmentOptionInput> TrueFalseOptions(List<AssessmentOptionInput> posted) => new()
    {
        new() { Text = "صح", TextEn = "True", IsCorrect = posted.ElementAtOrDefault(0)?.IsCorrect == true },
        new() { Text = "خطأ", TextEn = "False", IsCorrect = posted.ElementAtOrDefault(0)?.IsCorrect != true && posted.ElementAtOrDefault(1)?.IsCorrect == true }
    };

    /// <summary>
    /// Validates and cleans the posted parts (v2 spec section 5):
    ///   • 1..10 parts; a prompt is required on every part of a multi-part question;
    ///   • points &gt; 0 in 0.5 steps (choice+justification: choice points + the rubric total);
    ///   • SingleChoice / choice half: ≥ 2 options, exactly 1 correct; MultipleChoice: ≥ 2, ≥ 1 correct;
    ///     TrueFalse: «صح» / «خطأ» with exactly 1 correct; no empty option text;
    ///   • Numeric: an answer, tolerance ≥ 0; Written: rubric items summing to the part's points.
    /// </summary>
    private static List<AssessmentPartInput> NormalizeParts(List<AssessmentPartInput> parts, List<string> errors)
    {
        if (parts.Count == 0) { errors.Add(UiText.T("السؤال محتاج جزء واحد على الأقل.")); return parts; }
        if (parts.Count > MaxParts) errors.Add(UiText.T("الحد الأقصى {0} أجزاء للسؤال.", MaxParts));

        var result = new List<AssessmentPartInput>();
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            var name = parts.Count > 1 ? UiText.T("الجزء «{0}»", AssessmentLabels.Letter(i)) : UiText.T("السؤال");
            if (!Enum.IsDefined(p.Type)) { errors.Add(UiText.T("{0}: نوع غير صالح.", name)); continue; }
            if (parts.Count > 1 && string.IsNullOrWhiteSpace(p.Prompt)) errors.Add(UiText.T("{0}: اكتب نص الجزء.", name));
            if (p.Prompt?.Trim().Length > 2000) errors.Add(UiText.T("{0}: النص طويل جدًا.", name));

            var clean = new AssessmentPartInput
            {
                Type = p.Type,
                Prompt = p.Prompt?.Trim(),
                PromptEn = p.PromptEn?.Trim(),
                IsRedLine = p.IsRedLine,
                Points = p.Points,
                NumericAnswer = p.NumericAnswer,
                NumericTolerance = p.NumericTolerance,
                Unit = p.Unit,
                UnitEn = p.UnitEn,
                ModelAnswer = p.ModelAnswer,
                ModelAnswerEn = p.ModelAnswerEn,
                MaxChars = p.MaxChars,
                ChoicePoints = p.ChoicePoints
            };

            // ---- options ----
            if (p.Type == AssessmentPartType.TrueFalse)
            {
                clean.Options = TrueFalseOptions(p.Options);
                if (clean.Options.Count(o => o.IsCorrect) != 1) errors.Add(UiText.T("{0}: حدد الإجابة الصحيحة: صح أو خطأ.", name));
            }
            else if (AssessmentScoring.HasOptions(p.Type))
            {
                if (p.Options.Any(o => string.IsNullOrWhiteSpace(o.Text))) errors.Add(UiText.T("{0}: مفيش اختيار ينفع يبقى نصه فاضي — اكتبه أو امسحه.", name));
                if (p.Options.Any(o => o.Text?.Trim().Length > 500)) errors.Add(UiText.T("{0}: نص الاختيار طويل جدًا (الحد الأقصى 500 حرف).", name));
                clean.Options = p.Options.Where(o => !string.IsNullOrWhiteSpace(o.Text))
                    .Select(o => new AssessmentOptionInput { Text = o.Text!.Trim(), TextEn = Clean(o.TextEn, 500), IsCorrect = o.IsCorrect }).ToList();
                if (clean.Options.Count < 2) errors.Add(UiText.T("{0}: محتاج اختيارين على الأقل.", name));
                if (clean.Options.Count > MaxOptions) errors.Add(UiText.T("{0}: الحد الأقصى {1} اختيارات.", name, MaxOptions));
                var correct = clean.Options.Count(o => o.IsCorrect);
                if (p.Type == AssessmentPartType.MultipleChoice && correct < 1) errors.Add(UiText.T("{0}: حدد إجابة صحيحة واحدة على الأقل.", name));
                if (p.Type is AssessmentPartType.SingleChoice or AssessmentPartType.ChoiceWithJustification && correct != 1)
                    errors.Add(UiText.T("{0}: لازم يكون فيه إجابة صحيحة واحدة بالظبط.", name));
            }

            // ---- numeric ----
            if (p.Type == AssessmentPartType.Numeric)
            {
                if (p.NumericAnswer is null) errors.Add(UiText.T("{0}: اكتب الإجابة الرقمية الصحيحة.", name));
                if (p.NumericTolerance < 0) errors.Add(UiText.T("{0}: هامش السماح مينفعش يكون بالسالب.", name));
            }

            // ---- rubric (written / justification) ----
            if (AssessmentScoring.HasRubric(p.Type))
            {
                if (p.MaxChars is < 50 or > 10000) errors.Add(UiText.T("{0}: الحد الأقصى للحروف لازم يكون بين 50 و 10000.", name));
                if (p.Rubric.Count == 0) errors.Add(UiText.T("{0}: أضف عناصر الدرجة (Rubric) — المصحح بيدّي درجة لكل عنصر.", name));
                if (p.Rubric.Count > MaxRubricItems) errors.Add(UiText.T("{0}: الحد الأقصى {1} عناصر.", name, MaxRubricItems));
                if (p.Rubric.Any(r => string.IsNullOrWhiteSpace(r.Text))) errors.Add(UiText.T("{0}: كل عنصر في الـ Rubric محتاج نص.", name));
                if (p.Rubric.Any(r => r.Points <= 0 || !AssessmentScoring.IsValidStep(r.Points))) errors.Add(UiText.T("{0}: درجة كل عنصر لازم تكون أكبر من صفر وبخطوة 0.5.", name));
                clean.Rubric = p.Rubric.Where(r => !string.IsNullOrWhiteSpace(r.Text)).Select(r => new AssessmentRubricInput
                {
                    Text = r.Text!.Trim().Length > 500 ? r.Text.Trim()[..500] : r.Text.Trim(),
                    TextEn = Clean(r.TextEn, 500),
                    Points = r.Points,
                    ModelAnswer = Clean(r.ModelAnswer, 2000),
                    ModelAnswerEn = Clean(r.ModelAnswerEn, 2000)
                }).ToList();
                var rubricTotal = clean.Rubric.Sum(r => r.Points);
                if (p.Type == AssessmentPartType.ChoiceWithJustification)
                {
                    if (p.ChoicePoints is not decimal cp || cp <= 0 || !AssessmentScoring.IsValidStep(cp))
                        errors.Add(UiText.T("{0}: درجة الاختيار لازم تكون أكبر من صفر وبخطوة 0.5.", name));
                    // Points = choice points + rubric total (computed, never trusted from the browser).
                    clean.Points = (p.ChoicePoints ?? 0) + rubricTotal;
                }
                else if (rubricTotal != p.Points)
                {
                    errors.Add(UiText.T("{0}: مجموع عناصر الـ Rubric ({1}) لازم يساوي درجة الجزء ({2}).", name, AssessmentLabels.Points(rubricTotal), AssessmentLabels.Points(p.Points)));
                }
            }

            if (clean.Points <= 0 || !AssessmentScoring.IsValidStep(clean.Points) || clean.Points > 100)
                errors.Add(UiText.T("{0}: الدرجة لازم تكون أكبر من صفر (لحد 100) وبخطوة 0.5.", name));
            result.Add(clean);
        }
        return result;
    }

    /// <summary>Same checks as the other uploads (TicketsController: image content type; CompanyLogoService:
    /// size cap + real-content check, so a renamed file is rejected).</summary>
    private static async Task<string?> ValidateImageAsync(IFormFile image)
    {
        if (image.Length > MaxImageBytes)
            return UiText.T("حجم الصورة أكبر من {0} ميجابايت.", MaxImageBytes / (1024 * 1024));
        if (!image.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            || !ImageExtensions.Contains(Path.GetExtension(image.FileName)))
            return UiText.T("الملف لازم يكون صورة (JPG أو PNG أو WEBP أو GIF).");
        try
        {
            await using var stream = image.OpenReadStream();
            _ = await Image.IdentifyAsync(stream);
        }
        catch (Exception)
        {
            return UiText.T("الملف ليس صورة صالحة.");
        }
        return null;
    }

    private static string? ValidateCategoryName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return UiText.T("اسم التصنيف مطلوب.");
        if (name.Trim().Length > 200) return UiText.T("اسم التصنيف طويل جدًا.");
        return null;
    }

    private string? LocalOrNull(string? url) => !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url) ? url : null;

    private static string? Clean(string? value, int max)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        return v.Length > max ? v[..max] : v;
    }
}
