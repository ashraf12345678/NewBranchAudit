using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>One drawn question: its section (index into the drawn sections), the bank question with
/// its category, and its parts with options already in display order.</summary>
public sealed record DrawnQuestion(int SectionIndex, AssessmentQuestion Question, List<DrawnPart> Parts);

public sealed record DrawnPart(AssessmentQuestionPart Part, List<AssessmentOption> Options, List<AssessmentRubricItem> Rubric);

/// <summary>A section as the draw sees it (saved or posted by the builder).</summary>
public sealed record DrawSection(string Name, string? NameEn, int? PassPercent, IReadOnlyList<int> FixedQuestionIds,
    IReadOnlyList<(int CategoryId, int Count, decimal Points)> Rules);

/// <summary>
/// 2026-10-02: picks an attempt's questions — shared by «ابدأ الامتحان» (AssessmentAttemptService, which
/// then snapshots the result), the builder's «معاينة كمدير فرع» and the editor's «معاينة» (nothing saved).
/// v2: per SECTION, in section order: its fixed picks (in their order) then each random rule's Count
/// random usable questions of the category worth exactly the rule's points (fewer if the category
/// shrank). A question is drawn at most once per attempt (fixed picks win). Usable = active, in an
/// active category, with at least one part (the editor guarantees each part is complete).
/// Shuffle (when on) reorders questions INSIDE each section and the options of choice parts — never
/// true/false (صح/خطأ stays in order), never the parts of a question, never the sections.
/// </summary>
public static class AssessmentDraw
{
    public static IQueryable<AssessmentQuestion> Usable(IApplicationDbContext context) =>
        context.AssessmentQuestions.Where(q => q.IsActive && q.Category.IsActive && q.Parts.Any());

    public static async Task<List<DrawnQuestion>> DrawAsync(IApplicationDbContext context, IReadOnlyList<DrawSection> sections,
        bool shuffle, Random random, CancellationToken ct = default)
    {
        var fixedIds = sections.SelectMany(s => s.FixedQuestionIds).Distinct().ToList();
        var usableFixed = (await Usable(context).Where(q => fixedIds.Contains(q.Id)).Select(q => q.Id).ToListAsync(ct)).ToHashSet();

        var ruleCategories = sections.SelectMany(s => s.Rules).Select(r => r.CategoryId).Distinct().ToList();
        var pools = ruleCategories.Count == 0
            ? new Dictionary<(int, decimal), List<int>>()
            : (await Usable(context).Where(q => ruleCategories.Contains(q.CategoryId))
                    .Select(q => new { q.Id, q.CategoryId, q.Points })
                    .ToListAsync(ct))
                .GroupBy(q => (q.CategoryId, q.Points))
                .ToDictionary(g => g.Key, g => g.Select(q => q.Id).OrderBy(id => id).ToList());

        var picked = new List<(int Section, int QuestionId)>();
        var used = new HashSet<int>();
        for (var s = 0; s < sections.Count; s++)
        {
            var section = new List<int>();
            foreach (var id in sections[s].FixedQuestionIds)
                if (usableFixed.Contains(id) && used.Add(id)) section.Add(id);

            foreach (var rule in sections[s].Rules.Where(r => r.Count > 0))
            {
                if (!pools.TryGetValue((rule.CategoryId, rule.Points), out var pool)) continue;
                var drawn = pool.Where(id => !used.Contains(id)).OrderBy(_ => random.Next()).Take(rule.Count).ToList();
                // shuffle off: questions by number inside each rule
                foreach (var id in shuffle ? drawn : drawn.OrderBy(x => x).ToList()) { used.Add(id); section.Add(id); }
            }

            if (shuffle) section = section.OrderBy(_ => random.Next()).ToList();
            picked.AddRange(section.Select(id => (s, id)));
        }

        if (picked.Count == 0)
            return new List<DrawnQuestion>();

        var ids = picked.Select(p => p.QuestionId).ToList();
        var questions = await context.AssessmentQuestions
            .AsNoTracking()
            .Include(q => q.Category)
            .Include(q => q.Parts).ThenInclude(p => p.Options)
            .Include(q => q.Parts).ThenInclude(p => p.RubricItems)
            .AsSplitQuery()
            .Where(q => ids.Contains(q.Id))
            .ToDictionaryAsync(q => q.Id, ct);

        return picked.Where(p => questions.ContainsKey(p.QuestionId)).Select(p =>
        {
            var q = questions[p.QuestionId];
            var parts = q.Parts.OrderBy(x => x.Order).ThenBy(x => x.Id).Select(part =>
            {
                var options = part.Options.OrderBy(o => o.Order).ThenBy(o => o.Id).ToList();
                if (shuffle && part.Type != AssessmentPartType.TrueFalse)
                    options = options.OrderBy(_ => random.Next()).ToList();
                return new DrawnPart(part, options, part.RubricItems.OrderBy(r => r.Order).ThenBy(r => r.Id).ToList());
            }).ToList();
            return new DrawnQuestion(p.Section, q, parts);
        }).ToList();
    }

    /// <summary>Usable questions per category per points value (the builder's «متاح N» and the publish validation).</summary>
    public static async Task<Dictionary<int, Dictionary<decimal, int>>> AvailableByCategoryAsync(IApplicationDbContext context, CancellationToken ct = default) =>
        (await Usable(context)
            .GroupBy(q => new { q.CategoryId, q.Points })
            .Select(g => new { g.Key.CategoryId, g.Key.Points, Count = g.Count() })
            .ToListAsync(ct))
        .GroupBy(x => x.CategoryId)
        .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.Points, x => x.Count));

    /// <summary>
    /// The exam page model for a preview (builder or editor): no ids that mean anything, nothing
    /// saved, and — like the real exam page — no answer key at all.
    /// </summary>
    public static ExamViewModel PreviewModel(string examName, IReadOnlyList<DrawSection> sections, List<DrawnQuestion> drawn,
        int passingPercent, int maxAttempts, int? timeLimitMinutes)
    {
        var vm = new ExamViewModel
        {
            IsPreview = true,
            ExamName = examName,
            TakerName = UiText.T("معاينة كمدير فرع"),
            AttemptNumber = 1,
            MaxAttempts = Math.Max(1, maxAttempts),
            PassingPercent = passingPercent,
            RemainingSeconds = timeLimitMinutes * 60,
            MaxPoints = drawn.Sum(d => d.Question.Points),
            Sections = sections.Select((s, i) => new ExamSectionView { Index = i, Name = UiLanguage.Pick(s.Name, s.NameEn) }).ToList()
        };
        var partId = 0;
        var optionId = 0;
        vm.Questions = drawn.Select((d, i) => new ExamQuestionView
        {
            Id = i + 1,
            SectionIndex = d.SectionIndex,
            SectionName = vm.Sections.ElementAtOrDefault(d.SectionIndex)?.Name ?? string.Empty,
            CategoryName = UiLanguage.Pick(d.Question.Category.Name, d.Question.Category.NameEn),
            Stem = UiLanguage.Pick(d.Question.Stem, d.Question.StemEn),
            ImageUrl = d.Question.ImagePath,
            Kind = AssessmentScoring.KindOf(d.Parts.Select(p => p.Part.Type).ToList()),
            Points = d.Question.Points,
            Parts = d.Parts.Select(p => new ExamPartView
            {
                Id = ++partId,
                Label = d.Parts.Count > 1 ? p.Part.Label : null,
                Prompt = p.Part.Prompt is null ? null : UiLanguage.Pick(p.Part.Prompt, p.Part.PromptEn),
                Type = p.Part.Type,
                Points = p.Part.Points,
                IsRedLine = p.Part.IsRedLine,
                Unit = p.Part.Unit is null ? null : UiLanguage.Pick(p.Part.Unit, p.Part.UnitEn),
                MaxChars = p.Part.MaxChars,
                Options = p.Options.Select(o => new ExamOptionView { Id = ++optionId, Text = UiLanguage.Pick(o.Text, o.TextEn) }).ToList()
            }).ToList()
        }).ToList();
        return vm;
    }
}
