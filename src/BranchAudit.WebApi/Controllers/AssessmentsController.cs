using System.Globalization;
using System.Text.Json;
using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-02: Employee Assessments — exams («الامتحانات»): list, builder (mockup 2), preview as a
/// branch manager (sample draw, nothing saved), copy, archive/restore, and assigning (mockup 3).
/// QualityManager-tier only. v2 (same day): an exam is SECTIONS (each: fixed picks and/or random rules
/// that draw questions of ONE points value, optional minimum %) + result BANDS. Rules:
///   • Publishing needs ≥ 1 question and no empty section; a random rule's count can't exceed the
///     usable questions of its category at its points.
///   • Bands must cover 0–100 with no gaps/overlaps (error); a pass mark that disagrees with the bands
///     is only a WARNING (the real paper exam has one — surfaced, never silently fixed).
///   • Once an exam has attempts, its sections / picks / rules / bands / pass mark are read-only
///     (old results must stay comparable); name, instructions and the other settings stay editable.
///     «نسخ الامتحان» makes an editable copy.
///   • Never hard-deleted: «أرشفة» (Status = Archived) is the soft delete.
/// </summary>
[Authorize(Policy = Policies.ManageAssessments)]
public class AssessmentsController : Controller
{
    private const int MaxSections = 12;
    private const int MaxBands = 8;

    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IAssessmentSuggestionService _suggestions;
    private readonly IAssessmentAssignmentService _assignments;

    public AssessmentsController(IApplicationDbContext context, ICurrentUserService currentUser,
        IAssessmentSuggestionService suggestions, IAssessmentAssignmentService assignments)
    {
        _context = context;
        _currentUser = currentUser;
        _suggestions = suggestions;
        _assignments = assignments;
    }

    [HttpGet]
    public async Task<IActionResult> Index(bool archived = false)
    {
        var exams = await _context.Assessments
            .Where(a => archived ? a.Status == AssessmentStatus.Archived : a.Status != AssessmentStatus.Archived)
            .OrderByDescending(a => a.Id)
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.NameEn,
                a.Status,
                a.TimeLimitMinutes,
                a.PassingPercent,
                a.CreatedAt,
                Sections = a.Sections.Count(),
                FixedCount = a.FixedQuestions.Count(),
                RuleSum = a.CategoryRules.Sum(r => (int?)r.Count) ?? 0,
                FixedPoints = a.FixedQuestions.Sum(f => (decimal?)f.Question.Points) ?? 0,
                RulePoints = a.CategoryRules.Sum(r => (decimal?)(r.Count * r.QuestionPoints)) ?? 0,
                Assigned = a.Assignments.Count(x => x.CancelledAt == null),
                Completed = a.Assignments.Count(x => x.CancelledAt == null && x.Attempts.Any(t => t.SubmittedAt != null))
            })
            .ToListAsync();

        // Best graded score per completed assignment (SQL Server can't AVG over a MAX subquery → averaged here).
        var examIds = exams.Select(e => e.Id).ToList();
        var best = await _context.AssessmentAttempts
            .Where(t => (t.Status == AssessmentAttemptStatus.Graded || t.Status == AssessmentAttemptStatus.Released)
                && t.Assignment.CancelledAt == null && examIds.Contains(t.Assignment.AssessmentId))
            .GroupBy(t => new { t.AssignmentId, t.Assignment.AssessmentId })
            .Select(g => new { g.Key.AssessmentId, Best = g.Max(t => t.ScorePercent) })
            .ToListAsync();
        var avgByExam = best.GroupBy(b => b.AssessmentId).ToDictionary(g => g.Key, g => Math.Round(g.Average(b => b.Best), 1));

        var vm = new AssessmentsIndexViewModel
        {
            ShowArchived = archived,
            ArchivedCount = await _context.Assessments.CountAsync(a => a.Status == AssessmentStatus.Archived),
            Rows = exams.Select(e => new AssessmentListRow
            {
                Id = e.Id,
                Name = UiLanguage.Pick(e.Name, e.NameEn),
                Status = e.Status,
                SectionCount = e.Sections,
                QuestionCount = e.FixedCount + e.RuleSum,
                MaxPoints = e.FixedPoints + e.RulePoints,
                TimeLimitMinutes = e.TimeLimitMinutes,
                PassingPercent = e.PassingPercent,
                AssignmentCount = e.Assigned,
                CompletedCount = e.Completed,
                AverageScore = avgByExam.TryGetValue(e.Id, out var avg) ? avg : null,
                CreatedAt = e.CreatedAt
            }).ToList()
        };
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var vm = new AssessmentBuilderViewModel
        {
            Sections = new List<AssessmentSectionInput> { new() { Name = AssessmentDefaults.FirstSectionName, NameEn = AssessmentDefaults.FirstSectionNameEn } },
            Bands = AssessmentDefaults.Bands().Select(ToBandInput).ToList()
        };
        await FillOptionsAsync(vm);
        return View("Builder", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, bool assign = false)
    {
        var exam = await LoadExamAsync(id);
        if (exam is null)
            return NotFound();

        var vm = ToBuilder(exam);
        vm.AttemptCount = await AttemptCountAsync(id);
        vm.IsLocked = vm.AttemptCount > 0;
        vm.OpenAssign = assign && exam.Status == AssessmentStatus.Published;
        await FillOptionsAsync(vm);
        return View("Builder", vm);
    }

    /// <summary>
    /// «حفظ كمسودة» (submitAction=draft), «نشر» (publish) and «حفظ وإسناد» (assign = publish, then the
    /// assign modal opens). An existing published exam stays published on a plain save.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(AssessmentBuilderViewModel input, string? submitAction)
    {
        Assessment? exam = null;
        var attemptCount = 0;
        if (input.Id is int id)
        {
            exam = await LoadExamAsync(id, tracked: true);
            if (exam is null)
                return NotFound();
            attemptCount = await AttemptCountAsync(id);
        }
        var locked = attemptCount > 0;
        var wantsPublish = submitAction is "publish" or "assign";

        var errors = new List<string>();
        var name = input.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name)) errors.Add(UiText.T("اسم الامتحان مطلوب."));
        else if (name.Length > 200) errors.Add(UiText.T("اسم الامتحان طويل جدًا."));
        if (input.Instructions?.Trim().Length > 2000) errors.Add(UiText.T("التعليمات طويلة جدًا (الحد الأقصى 2000 حرف)."));
        if (!locked && input.PassingPercent is < 1 or > 100) errors.Add(UiText.T("درجة النجاح لازم تكون بين 1 و 100."));
        if (input.TimeLimitMinutes is < 1 or > 600) errors.Add(UiText.T("الوقت لازم يكون بين 1 و 600 دقيقة (أو سيبه فاضي من غير حد)."));
        if (input.MaxAttempts is < 1 or > 10) errors.Add(UiText.T("عدد المحاولات لازم يكون بين 1 و 10."));
        if (input.CooldownHours is < 0 or > 720) errors.Add(UiText.T("الوقت بين المحاولات لازم يكون بين 0 و 720 ساعة."));
        if (exam?.Status == AssessmentStatus.Archived && wantsPublish) errors.Add(UiText.T("الامتحان مؤرشف — رجّعه الأول."));

        // Structure: read-only once there are attempts (the posted JSON is ignored).
        var structure = locked ? FromExam(exam!) : ParseStructure(input.StructureJson, errors);
        if (!locked && errors.Count == 0)
            await ValidateStructureAsync(structure, exam, wantsPublish, errors);

        if (errors.Count > 0)
        {
            input.Sections = structure.Sections;
            input.Bands = structure.Bands;
            input.AttemptCount = attemptCount;
            input.IsLocked = locked;
            input.Status = exam?.Status ?? AssessmentStatus.Draft;
            if (locked) input.PassingPercent = exam!.PassingPercent;
            input.ErrorMessages = errors;
            await FillOptionsAsync(input);
            return View("Builder", input);
        }

        var isNew = exam is null;
        exam ??= new Assessment { CreatedByUserId = _currentUser.UserId!, Status = AssessmentStatus.Draft };
        exam.Name = name!;
        exam.NameEn = Clean(input.NameEn, 200);
        exam.Instructions = Clean(input.Instructions, 2000);
        exam.TimeLimitMinutes = input.TimeLimitMinutes;
        exam.MaxAttempts = input.MaxAttempts;
        exam.CooldownHours = input.CooldownHours;
        exam.ShowAnswersAfterSubmit = input.ShowAnswersAfterSubmit;
        exam.ShuffleQuestionsAndOptions = input.ShuffleQuestionsAndOptions;
        exam.ShowResultImmediately = input.ShowResultImmediately;
        if (wantsPublish) exam.Status = AssessmentStatus.Published;
        if (!isNew) exam.UpdatedAt = DateTime.UtcNow;

        var db = (DbContext)_context;
        await using var tx = await db.Database.BeginTransactionAsync();
        if (isNew) _context.Assessments.Add(exam);
        if (!locked)
        {
            exam.PassingPercent = input.PassingPercent;
            // Replace the structure as a set: delete first (own SaveChanges, so the unique
            // (exam, question) index never sees the old and new pick at once), then insert.
            _context.AssessmentSections.RemoveRange(exam.Sections);
            _context.AssessmentResultBands.RemoveRange(exam.Bands);
            await _context.SaveChangesAsync();
            exam.Sections.Clear();
            exam.Bands.Clear();
            for (var s = 0; s < structure.Sections.Count; s++)
            {
                var input2 = structure.Sections[s];
                var section = new AssessmentSection
                {
                    Assessment = exam,
                    Order = s,
                    Name = input2.Name!.Trim(),
                    NameEn = Clean(input2.NameEn, 200),
                    PassPercent = input2.PassPercent
                };
                for (var i = 0; i < input2.FixedQuestionIds.Count; i++)
                    section.FixedQuestions.Add(new AssessmentFixedQuestion { Assessment = exam, QuestionId = input2.FixedQuestionIds[i], Order = i });
                foreach (var r in input2.Rules)
                    section.CategoryRules.Add(new AssessmentCategoryRule { Assessment = exam, CategoryId = r.CategoryId, Count = r.Count, QuestionPoints = r.QuestionPoints });
                exam.Sections.Add(section);
            }
            foreach (var b in structure.Bands)
                exam.Bands.Add(new AssessmentResultBand
                {
                    MinPercent = b.MinPercent,
                    MaxPercent = b.MaxPercent,
                    Label = b.Label!.Trim(),
                    LabelEn = Clean(b.LabelEn, 100),
                    Description = Clean(b.Description, 500),
                    DescriptionEn = Clean(b.DescriptionEn, 500),
                    Tone = b.Tone,
                    RequiresRetake = b.RequiresRetake
                });
        }
        await _context.SaveChangesAsync();
        await tx.CommitAsync();

        TempData["ToastSuccess"] = submitAction switch
        {
            "publish" or "assign" => UiText.T("تم حفظ ونشر الامتحان."),
            _ => exam.Status == AssessmentStatus.Draft ? UiText.T("تم حفظ الامتحان كمسودة.") : UiText.T("تم حفظ الامتحان.")
        };
        return RedirectToAction(nameof(Edit), new { id = exam.Id, assign = submitAction == "assign" ? true : (bool?)null });
    }

    /// <summary>«معاينة كمدير فرع» of the builder's CURRENT (possibly unsaved) state: a sample draw rendered
    /// with the take-exam UI, read-only, nothing saved. Opened in a new tab (formtarget).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Preview(AssessmentBuilderViewModel input)
    {
        var errors = new List<string>();
        var structure = ParseStructure(input.StructureJson, errors);
        if (input.Id is int id && await AttemptCountAsync(id) > 0 && await LoadExamAsync(id) is { } saved)
            structure = FromExam(saved); // locked exams draw from what is saved, not from the (ignored) posted structure

        var sections = ToDrawSections(structure);
        var drawn = await AssessmentDraw.DrawAsync(_context, sections, input.ShuffleQuestionsAndOptions, Random.Shared);
        var name = string.IsNullOrWhiteSpace(input.Name) ? UiText.T("امتحان بدون اسم") : UiLanguage.Pick(input.Name.Trim(), input.NameEn);
        return View("~/Views/MyAssessments/Exam.cshtml",
            AssessmentDraw.PreviewModel(name, sections, drawn, input.PassingPercent, input.MaxAttempts, input.TimeLimitMinutes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Copy(int id)
    {
        var exam = await LoadExamAsync(id);
        if (exam is null)
            return NotFound();

        var copy = new Assessment
        {
            Name = Truncate(UiText.T("{0} (نسخة)", exam.Name), 200),
            NameEn = exam.NameEn is null ? null : Truncate(exam.NameEn + " (copy)", 200),
            Instructions = exam.Instructions,
            PassingPercent = exam.PassingPercent,
            TimeLimitMinutes = exam.TimeLimitMinutes,
            MaxAttempts = exam.MaxAttempts,
            CooldownHours = exam.CooldownHours,
            ShowAnswersAfterSubmit = exam.ShowAnswersAfterSubmit,
            ShuffleQuestionsAndOptions = exam.ShuffleQuestionsAndOptions,
            ShowResultImmediately = exam.ShowResultImmediately,
            Status = AssessmentStatus.Draft,
            CreatedByUserId = _currentUser.UserId!
        };
        foreach (var s in exam.Sections.OrderBy(s => s.Order))
        {
            var section = new AssessmentSection { Assessment = copy, Order = s.Order, Name = s.Name, NameEn = s.NameEn, PassPercent = s.PassPercent };
            foreach (var f in s.FixedQuestions.OrderBy(f => f.Order))
                section.FixedQuestions.Add(new AssessmentFixedQuestion { Assessment = copy, QuestionId = f.QuestionId, Order = f.Order });
            foreach (var r in s.CategoryRules.OrderBy(r => r.Id))
                section.CategoryRules.Add(new AssessmentCategoryRule { Assessment = copy, CategoryId = r.CategoryId, Count = r.Count, QuestionPoints = r.QuestionPoints });
            copy.Sections.Add(section);
        }
        foreach (var b in exam.Bands)
            copy.Bands.Add(new AssessmentResultBand
            {
                MinPercent = b.MinPercent, MaxPercent = b.MaxPercent, Label = b.Label, LabelEn = b.LabelEn,
                Description = b.Description, DescriptionEn = b.DescriptionEn, Tone = b.Tone, RequiresRetake = b.RequiresRetake
            });
        _context.Assessments.Add(copy);
        await _context.SaveChangesAsync();

        TempData["ToastSuccess"] = UiText.T("اتعملت نسخة قابلة للتعديل كمسودة.");
        return RedirectToAction(nameof(Edit), new { id = copy.Id });
    }

    /// <summary>Soft delete. Existing open assignments stay takeable (like a deleted template's pending
    /// visits); the exam just can't be assigned again until it's restored.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Archive(int id)
    {
        var exam = await _context.Assessments.FirstOrDefaultAsync(a => a.Id == id);
        if (exam is null)
            return NotFound();
        exam.Status = AssessmentStatus.Archived;
        exam.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        TempData["ToastSuccess"] = UiText.T("تم أرشفة الامتحان.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id)
    {
        var exam = await _context.Assessments.FirstOrDefaultAsync(a => a.Id == id);
        if (exam is null)
            return NotFound();
        exam.Status = AssessmentStatus.Draft;
        exam.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        TempData["ToastSuccess"] = UiText.T("الامتحان رجع كمسودة.");
        return RedirectToAction(nameof(Edit), new { id });
    }

    /// <summary>
    /// «إسناد الامتحان» (mockup 3): one AssessmentAssignment per selected Branch Manager (shared
    /// RecurrenceGroupId when recurring) + one notification each. Users who already have an open
    /// assignment of this exam are skipped and counted. Rules live in AssessmentAssignmentService.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign(int id, string? target, List<string>? userIds, DateOnly? dueDate,
        AssessmentRecurrence recurrence, bool reminder, string? returnUrl)
    {
        var back = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Action(nameof(Edit), new { id })!;
        if (!Enum.IsDefined(recurrence))
        {
            TempData["ToastError"] = UiText.T("قيمة التكرار غير صالحة.");
            return LocalRedirect(back);
        }

        var result = await _assignments.AssignAsync(id, target == "all", userIds ?? new(), dueDate, recurrence, reminder, _currentUser.UserId!);
        if (result.Error is not null)
            TempData["ToastError"] = result.Error;
        else
            TempData["ToastSuccess"] = result.Skipped > 0
                ? UiText.T("اتسند لـ {0} مدير فرع. اتخطّينا {1} عندهم الامتحان ده مفتوح بالفعل.", result.Created, result.Skipped)
                : UiText.T("اتسند لـ {0} مدير فرع.", result.Created);
        return LocalRedirect(back);
    }

    // ------------------------------------------------------------------ structure

    private static AssessmentStructureInput ParseStructure(string? json, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AssessmentStructureInput();
        try
        {
            return JsonSerializer.Deserialize<AssessmentStructureInput>(json, AssessmentLabels.Json) ?? new AssessmentStructureInput();
        }
        catch (JsonException)
        {
            errors.Add(UiText.T("بيانات الأقسام مش مفهومة — حدّث الصفحة وحاول تاني."));
            return new AssessmentStructureInput();
        }
    }

    private static AssessmentStructureInput FromExam(Assessment exam) => new()
    {
        Sections = exam.Sections.OrderBy(s => s.Order).ThenBy(s => s.Id).Select(s => new AssessmentSectionInput
        {
            Name = s.Name,
            NameEn = s.NameEn,
            PassPercent = s.PassPercent,
            FixedQuestionIds = s.FixedQuestions.OrderBy(f => f.Order).Select(f => f.QuestionId).ToList(),
            Rules = s.CategoryRules.OrderBy(r => r.Id).Select(r => new AssessmentRuleInput { CategoryId = r.CategoryId, Count = r.Count, QuestionPoints = r.QuestionPoints }).ToList()
        }).ToList(),
        Bands = exam.Bands.OrderByDescending(b => b.MinPercent).Select(ToBandInput).ToList()
    };

    private static List<DrawSection> ToDrawSections(AssessmentStructureInput structure) =>
        structure.Sections.Select(s => new DrawSection(
            string.IsNullOrWhiteSpace(s.Name) ? "—" : s.Name.Trim(), s.NameEn, s.PassPercent,
            s.FixedQuestionIds.Distinct().ToList(),
            s.Rules.Where(r => r.CategoryId > 0).Select(r => (r.CategoryId, r.Count, r.QuestionPoints)).ToList())).ToList();

    private static AssessmentBandInput ToBandInput(AssessmentResultBand b) => new()
    {
        MinPercent = b.MinPercent, MaxPercent = b.MaxPercent, Label = b.Label, LabelEn = b.LabelEn,
        Description = b.Description, DescriptionEn = b.DescriptionEn, Tone = b.Tone, RequiresRetake = b.RequiresRetake
    };

    /// <summary>Sections, picks, rules and bands (see the class summary for the rules). Mutates the
    /// input to the cleaned form (unknown / newly-deactivated picks dropped, duplicates removed).</summary>
    private async Task ValidateStructureAsync(AssessmentStructureInput structure, Assessment? exam, bool wantsPublish, List<string> errors)
    {
        var sections = structure.Sections;
        if (sections.Count == 0) errors.Add(UiText.T("الامتحان محتاج قسم واحد على الأقل."));
        if (sections.Count > MaxSections) errors.Add(UiText.T("الحد الأقصى {0} أقسام.", MaxSections));

        var previouslyPicked = exam?.FixedQuestions.Select(f => f.QuestionId).ToHashSet() ?? new HashSet<int>();
        var allIds = sections.SelectMany(s => s.FixedQuestionIds).Distinct().ToList();
        var known = (await _context.AssessmentQuestions.Where(q => allIds.Contains(q.Id))
                .Select(q => new { q.Id, Usable = q.IsActive && q.Category.IsActive && q.Parts.Any() })
                .ToListAsync())
            .ToDictionary(q => q.Id, q => q.Usable);
        var available = await AssessmentDraw.AvailableByCategoryAsync(_context);
        var categoryIds = sections.SelectMany(s => s.Rules).Select(r => r.CategoryId).Distinct().ToList();
        var categories = await _context.AssessmentCategories.Where(c => categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => UiLanguage.Pick(c.Name, c.NameEn));

        var seen = new HashSet<int>();
        var totalQuestions = 0;
        for (var i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            var label = string.IsNullOrWhiteSpace(s.Name) ? UiText.T("القسم {0}", i + 1) : s.Name.Trim();
            if (string.IsNullOrWhiteSpace(s.Name)) errors.Add(UiText.T("القسم {0}: اكتب اسم القسم.", i + 1));
            else if (s.Name.Trim().Length > 200) errors.Add(UiText.T("«{0}»: اسم القسم طويل جدًا.", label));
            if (s.PassPercent is < 1 or > 100) errors.Add(UiText.T("«{0}»: الحد الأدنى للقسم لازم يكون بين 1 و 100 (أو فاضي).", label));

            // A deactivated question may stay picked (it's skipped when drawing) but can't be newly added;
            // a question appears once per exam.
            s.FixedQuestionIds = s.FixedQuestionIds
                .Where(id => known.TryGetValue(id, out var usable) && (usable || previouslyPicked.Contains(id)))
                .Where(seen.Add)
                .ToList();

            s.Rules = s.Rules.Where(r => r.CategoryId > 0).ToList();
            if (s.Rules.GroupBy(r => (r.CategoryId, r.QuestionPoints)).Any(g => g.Count() > 1))
                errors.Add(UiText.T("«{0}»: نفس التصنيف بنفس الدرجة مكتوب مرتين — اجمعهم في سطر واحد.", label));
            foreach (var r in s.Rules)
            {
                if (!categories.TryGetValue(r.CategoryId, out var catName)) { errors.Add(UiText.T("تصنيف غير موجود.")); continue; }
                var avail = available.GetValueOrDefault(r.CategoryId)?.GetValueOrDefault(r.QuestionPoints) ?? 0;
                if (r.Count < 1) errors.Add(UiText.T("«{0}»: عدد الأسئلة من «{1}» لازم يكون 1 على الأقل.", label, catName));
                else if (r.Count > avail)
                    errors.Add(UiText.T("«{0}»: طالب {1} سؤال من «{2}» بدرجة {3} والمتاح {4} بس — كل أسئلة القاعدة لازم تبقى بنفس الدرجة عشان الدرجة الكلية تفضل ثابتة.",
                        label, r.Count, catName, AssessmentLabels.Points(r.QuestionPoints), avail));
            }

            var count = s.FixedQuestionIds.Count(id => known.GetValueOrDefault(id)) + s.Rules.Sum(r => Math.Max(0, r.Count));
            totalQuestions += count;
            if (wantsPublish && count == 0) errors.Add(UiText.T("«{0}»: القسم فاضي — ضيف أسئلة أو امسحه.", label));
        }
        if (wantsPublish && totalQuestions == 0) errors.Add(UiText.T("النشر محتاج سؤال واحد على الأقل."));

        // ---- bands ----
        var bands = structure.Bands;
        if (bands.Count == 0) errors.Add(UiText.T("أضف مستوى تقييم واحد على الأقل (0–100)."));
        if (bands.Count > MaxBands) errors.Add(UiText.T("الحد الأقصى {0} مستويات.", MaxBands));
        if (bands.Any(b => string.IsNullOrWhiteSpace(b.Label))) errors.Add(UiText.T("كل مستوى محتاج اسم."));
        if (bands.Any(b => b.Label?.Trim().Length > 100)) errors.Add(UiText.T("اسم المستوى طويل جدًا (الحد الأقصى 100 حرف)."));
        if (bands.Any(b => !Enum.IsDefined(b.Tone))) errors.Add(UiText.T("لون المستوى غير صالح."));
        foreach (var issue in AssessmentScoring.ValidateBands(bands.Select(b => (b.MinPercent, b.MaxPercent)).ToList()))
            errors.Add(BandIssueText(issue));
    }

    public static string BandIssueText(BandIssue issue) => issue.Kind switch
    {
        BandIssueKind.OutOfRange => UiText.T("المستويات لازم تكون بين 0 و 100."),
        BandIssueKind.MinAboveMax => UiText.T("في مستوى بدايته ({0}) أكبر من نهايته.", issue.At),
        BandIssueKind.NotFromZero => UiText.T("المستويات لازم تبدأ من 0 (أقل مستوى بيبدأ من {0}).", issue.At),
        BandIssueKind.NotToHundred => UiText.T("المستويات لازم توصل لـ 100 (أعلى مستوى بيخلص عند {0}).", issue.At),
        BandIssueKind.Gap => UiText.T("فيه فجوة في المستويات عند {0}% — مفيش مستوى بيغطيها.", issue.At),
        BandIssueKind.Overlap => UiText.T("فيه مستويين بيتداخلوا عند {0}%.", issue.At),
        _ => string.Empty
    };

    // ------------------------------------------------------------------ helpers

    private async Task<Assessment?> LoadExamAsync(int id, bool tracked = false)
    {
        var query = _context.Assessments
            .Include(a => a.Sections).ThenInclude(s => s.FixedQuestions)
            .Include(a => a.Sections).ThenInclude(s => s.CategoryRules)
            .Include(a => a.Bands)
            .Include(a => a.FixedQuestions)
            .AsSplitQuery()
            .AsQueryable();
        if (!tracked) query = query.AsNoTracking();
        return await query.FirstOrDefaultAsync(a => a.Id == id);
    }

    private Task<int> AttemptCountAsync(int assessmentId) =>
        _context.AssessmentAttempts.CountAsync(t => t.Assignment.AssessmentId == assessmentId);

    private static AssessmentBuilderViewModel ToBuilder(Assessment a)
    {
        var structure = FromExam(a);
        return new AssessmentBuilderViewModel
        {
            Id = a.Id,
            Name = a.Name,
            NameEn = a.NameEn,
            Instructions = a.Instructions,
            PassingPercent = a.PassingPercent,
            TimeLimitMinutes = a.TimeLimitMinutes,
            MaxAttempts = a.MaxAttempts,
            CooldownHours = a.CooldownHours,
            ShowAnswersAfterSubmit = a.ShowAnswersAfterSubmit,
            ShuffleQuestionsAndOptions = a.ShuffleQuestionsAndOptions,
            ShowResultImmediately = a.ShowResultImmediately,
            Status = a.Status,
            Sections = structure.Sections,
            Bands = structure.Bands
        };
    }

    /// <summary>Picker data (no answers), the audit-link suggestion, and the assign modal.</summary>
    private async Task FillOptionsAsync(AssessmentBuilderViewModel vm)
    {
        var picked = vm.Sections.SelectMany(s => s.FixedQuestionIds).ToHashSet();
        var rows = await _context.AssessmentQuestions
            .Where(q => (q.IsActive && q.Category.IsActive && q.Parts.Any()) || picked.Contains(q.Id))
            .OrderBy(q => q.Category.Order).ThenBy(q => q.Id)
            .Select(q => new
            {
                q.Id,
                Text = UiLanguage.IsEnglish && q.StemEn != null ? q.StemEn : q.Stem,
                Types = q.Parts.OrderBy(p => p.Order).Select(p => p.Type).ToList(),
                HasRedLine = q.Parts.Any(p => p.IsRedLine),
                q.Points,
                q.SkillType,
                q.CategoryId,
                CategoryName = UiLanguage.IsEnglish && q.Category.NameEn != null ? q.Category.NameEn : q.Category.Name,
                HasImage = q.ImagePath != null,
                IsActive = q.IsActive && q.Category.IsActive && q.Parts.Any()
            })
            .AsSplitQuery()
            .ToListAsync();
        vm.BankQuestions = rows.Select(q => new BankQuestionOption
        {
            Id = q.Id,
            Text = q.Text.Length > 220 ? q.Text[..220] + "…" : q.Text,
            Kind = AssessmentScoring.KindOf(q.Types),
            HasRedLine = q.HasRedLine,
            Points = q.Points,
            SkillType = q.SkillType,
            CategoryId = q.CategoryId,
            CategoryName = q.CategoryName,
            HasImage = q.HasImage,
            IsActive = q.IsActive
        }).ToList();

        var available = await AssessmentDraw.AvailableByCategoryAsync(_context);
        var skills = (await AssessmentDraw.Usable(_context)
                .GroupBy(q => new { q.CategoryId, q.Points, q.SkillType })
                .Select(g => new { g.Key.CategoryId, g.Key.Points, g.Key.SkillType, Count = g.Count() })
                .ToListAsync())
            .GroupBy(x => (x.CategoryId, x.Points))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Count).First().SkillType);
        var ruleCategories = vm.Sections.SelectMany(s => s.Rules).Select(r => r.CategoryId).ToHashSet();
        vm.BankCategories = (await _context.AssessmentCategories
                .Where(c => c.IsActive || ruleCategories.Contains(c.Id))
                .OrderBy(c => c.Order).ThenBy(c => c.Name)
                .Select(c => new { c.Id, c.Name, c.NameEn, c.IsActive })
                .ToListAsync())
            .Select(c => new BankCategoryOption
            {
                Id = c.Id,
                Name = UiLanguage.Pick(c.Name, c.NameEn),
                IsActive = c.IsActive,
                AvailableByPoints = (available.GetValueOrDefault(c.Id) ?? new Dictionary<decimal, int>())
                    .OrderBy(x => x.Key).ToDictionary(x => PointsKey(x.Key), x => x.Value),
                SkillByPoints = skills.Where(s => s.Key.CategoryId == c.Id).ToDictionary(s => PointsKey(s.Key.Points), s => s.Value)
            })
            .ToList();

        // Section 6 hint: «اقتراح: N فروع بتقع في …» for the exam's linked audit categories.
        var categoryIds = vm.BankQuestions.Where(q => picked.Contains(q.Id)).Select(q => q.CategoryId)
            .Concat(vm.Sections.SelectMany(s => s.Rules).Select(r => r.CategoryId));
        var names = await _suggestions.RelatedNamesForCategoriesAsync(categoryIds);
        var weak = await _suggestions.WeakBranchesAsync(names);
        if (weak.Count > 0)
        {
            var top = weak.OrderByDescending(w => w.Value.Count).First();
            vm.SuggestionText = UiText.T("{0} فروع بتقع في تصنيف «{1}» في آخر الزيارات — الامتحان ده مناسب ليهم.", top.Value.Count, top.Key);
        }

        if (vm.Id is int id && vm.Status == AssessmentStatus.Published)
            vm.Assign = await _assignments.BuildAssignModalAsync(id, Url.Action(nameof(Edit), new { id })!);
    }

    /// <summary>"4", "4.5" — the JSON key of a points value (invariant).</summary>
    public static string PointsKey(decimal points) => points.ToString("0.#", CultureInfo.InvariantCulture);

    private static string? Clean(string? value, int max)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        return v.Length > max ? v[..max] : v;
    }

    private static string Truncate(string value, int max) => value.Length > max ? value[..max] : value;
}
