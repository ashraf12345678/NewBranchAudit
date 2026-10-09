using System.Globalization;
using System.Text;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Assessments;

/// <summary>How a question looks in badges/filters — computed from its parts, never stored.</summary>
public enum AssessmentQuestionKind
{
    SingleChoice,
    TrueFalse,
    /// <summary>Two or more TrueFalse parts — rendered as a compact statement list.</summary>
    TrueFalseSet,
    MultipleChoice,
    Numeric,
    Written,
    ChoiceWithJustification,
    /// <summary>Two or more parts of mixed types.</summary>
    Composite
}

/// <summary>Score of one attempt section after grading.</summary>
public sealed record SectionOutcome(int SectionId, decimal Score, decimal MaxPoints, decimal Percent, bool MetMinimum, bool RedLineFailed);

/// <summary>The final numbers of one attempt (see <see cref="AssessmentScoring.Compute"/>).</summary>
public sealed record AttemptOutcome(
    decimal TotalPoints,
    decimal MaxPoints,
    decimal Percent,
    bool Passed,
    bool RedLineFailed,
    int CorrectQuestions,
    IReadOnlyList<SectionOutcome> Sections,
    AssessmentResultBand? Band);

/// <summary>Something wrong with an exam's bands (formatted into a message by the WebApi layer).</summary>
public enum BandIssueKind { None, OutOfRange, MinAboveMax, NotFromZero, NotToHundred, Gap, Overlap }

public sealed record BandIssue(BandIssueKind Kind, int At);

/// <summary>A range where the pass mark and a band disagree (WARNING only — the real exam has one).</summary>
public sealed record PassMarkConflict(int From, int To, bool BandRequiresRetake, string BandLabel);

/// <summary>
/// 2026-10-02 (v2): the ONE place that grades parts and computes an attempt's final result — used by
/// submit, the auto-submit sweep, manual grading and release. Pure functions over the attempt's
/// snapshot entities (no database), so they can be unit-tested directly.
///
/// Auto-grading (server only):
///   • SingleChoice / TrueFalse: full points if exactly one option is selected and it is correct, else 0.
///   • MultipleChoice: full points only if the selected set equals the correct set (all-or-nothing).
///   • Numeric: full points if |value − answer| ≤ tolerance, else 0; empty = 0.
///   • ChoiceWithJustification: the choice half (ChoicePoints) is auto-graded; the justification
///     waits for the grader (rubric). Written: waits for the grader.
///   • Red line on an auto-graded part: RedLineFailed when it doesn't get full points (for a
///     ChoiceWithJustification part: when the choice is wrong; the grader may also flag the written half).
/// Final computation:
///   • section score = sum of awarded points of its questions; section % = score / section max;
///   • total = sum of sections; % = total / exam max (1 dp, half away from zero);
///   • Passed = % ≥ PassingPercent AND every section with a PassPercent meets it AND no red-line failure;
///   • band = the band containing the % — or, after a red-line failure, the lowest RequiresRetake band
///     (the lowest band when none requires a retake), whatever the %.
/// Decimal math throughout; rounding happens once, on the percentages.
/// </summary>
public static class AssessmentScoring
{
    public const decimal PointStep = 0.5m;

    public static bool IsManual(AssessmentPartType type) =>
        type is AssessmentPartType.Written or AssessmentPartType.ChoiceWithJustification;

    public static bool HasOptions(AssessmentPartType type) =>
        type is AssessmentPartType.SingleChoice or AssessmentPartType.TrueFalse
            or AssessmentPartType.MultipleChoice or AssessmentPartType.ChoiceWithJustification;

    public static bool HasRubric(AssessmentPartType type) =>
        type is AssessmentPartType.Written or AssessmentPartType.ChoiceWithJustification;

    /// <summary>True for 0, 0.5, 1, 1.5, …</summary>
    public static bool IsValidStep(decimal value) => value * 2 == decimal.Truncate(value * 2);

    public static AssessmentQuestionKind KindOf(IReadOnlyCollection<AssessmentPartType> partTypes)
    {
        if (partTypes.Count == 0) return AssessmentQuestionKind.SingleChoice;
        if (partTypes.Count > 1)
            return partTypes.All(t => t == AssessmentPartType.TrueFalse) ? AssessmentQuestionKind.TrueFalseSet : AssessmentQuestionKind.Composite;
        return partTypes.First() switch
        {
            AssessmentPartType.TrueFalse => AssessmentQuestionKind.TrueFalse,
            AssessmentPartType.MultipleChoice => AssessmentQuestionKind.MultipleChoice,
            AssessmentPartType.Numeric => AssessmentQuestionKind.Numeric,
            AssessmentPartType.Written => AssessmentQuestionKind.Written,
            AssessmentPartType.ChoiceWithJustification => AssessmentQuestionKind.ChoiceWithJustification,
            _ => AssessmentQuestionKind.SingleChoice
        };
    }

    /// <summary>
    /// A typed number → decimal. Accepts Western and Arabic-Indic digits (٠-٩ and ۰-۹), "," "." or "٫"
    /// as the decimal separator, "٬" / spaces as thousands separators, and a leading sign.
    /// Null for empty or unparseable input.
    /// </summary>
    public static decimal? ParseNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else if (ch is ',' or '٫') sb.Append('.');
            else if (ch is '٬' or ' ' or ' ' or '‏' or '‎' or '؜') continue;
            else if (ch is '−' or '–') sb.Append('-');
            else sb.Append(ch);
        }
        var text = sb.ToString();
        if (text.Count(c => c == '.') > 1) return null;
        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    /// <summary>Single / true-false / choice half: exactly one selected and it's correct. Multiple: selected set == correct set. Nothing selected = wrong.</summary>
    public static bool ChoiceIsCorrect(AssessmentPartType type, IReadOnlyCollection<(bool IsCorrect, bool IsSelected)> options)
    {
        var selected = options.Where(o => o.IsSelected).ToList();
        if (selected.Count == 0) return false;
        if (type == AssessmentPartType.MultipleChoice) return options.All(o => o.IsSelected == o.IsCorrect);
        return selected.Count == 1 && selected[0].IsCorrect;
    }

    public static bool NumericIsCorrect(decimal? value, decimal? answer, decimal tolerance) =>
        value is decimal v && answer is decimal a && Math.Abs(v - a) <= Math.Abs(tolerance);

    /// <summary>Has the taker given any answer to this part? (unanswered parts are counted on submit).</summary>
    public static bool IsAnswered(AssessmentAttemptPart part) => part.Type switch
    {
        AssessmentPartType.Numeric => part.NumericValue.HasValue,
        AssessmentPartType.Written => !string.IsNullOrWhiteSpace(part.WrittenText),
        AssessmentPartType.ChoiceWithJustification => part.Options.Any(o => o.IsSelected) || !string.IsNullOrWhiteSpace(part.WrittenText),
        _ => part.Options.Any(o => o.IsSelected)
    };

    /// <summary>Grades what the server can grade on submit. Manual parts keep AwardedPoints = null.</summary>
    public static void AutoGrade(AssessmentAttemptPart part)
    {
        var options = part.Options.Select(o => (o.IsCorrect, o.IsSelected)).ToList();
        switch (part.Type)
        {
            case AssessmentPartType.SingleChoice:
            case AssessmentPartType.TrueFalse:
            case AssessmentPartType.MultipleChoice:
                part.AwardedPoints = ChoiceIsCorrect(part.Type, options) ? part.Points : 0;
                part.AutoGraded = true;
                part.RedLineFailed = part.IsRedLine && part.AwardedPoints < part.Points;
                break;
            case AssessmentPartType.Numeric:
                part.AwardedPoints = NumericIsCorrect(part.NumericValue, part.NumericAnswer, part.NumericTolerance) ? part.Points : 0;
                part.AutoGraded = true;
                part.RedLineFailed = part.IsRedLine && part.AwardedPoints < part.Points;
                break;
            case AssessmentPartType.ChoiceWithJustification:
                var choiceOk = ChoiceIsCorrect(AssessmentPartType.SingleChoice, options);
                part.ChoiceAwardedPoints = choiceOk ? part.ChoicePoints ?? 0 : 0;
                part.AutoGraded = false;
                part.AwardedPoints = null;
                part.RedLineFailed = part.IsRedLine && !choiceOk;
                break;
            default: // Written
                part.AutoGraded = false;
                part.AwardedPoints = null;
                part.RedLineFailed = false;
                break;
        }
    }

    /// <summary>
    /// Manual part: AwardedPoints = choice half + the sum of the rubric items, once EVERY item has its
    /// points (partial grading leaves it null, so the attempt can't be released half-graded).
    /// A part without rubric items keeps whatever single value the grader set.
    /// </summary>
    public static void ApplyRubric(AssessmentAttemptPart part)
    {
        if (part.RubricItems.Count == 0) return;
        part.AwardedPoints = part.RubricItems.All(r => r.AwardedPoints.HasValue)
            ? (part.ChoiceAwardedPoints ?? 0) + part.RubricItems.Sum(r => r.AwardedPoints!.Value)
            : null;
    }

    public static bool IsGraded(AssessmentAttemptPart part) => part.AwardedPoints.HasValue;

    /// <summary>score / max × 100, one decimal, half away from zero; 0 when max is 0.</summary>
    public static decimal Percent(decimal score, decimal max) =>
        max <= 0 ? 0 : Math.Round(score * 100m / max, 1, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The final result of a fully graded attempt (every part has AwardedPoints; an ungraded part
    /// counts 0 — callers only compute when grading is complete). Needs Sections → and Questions →
    /// Parts loaded. Doesn't modify the attempt — see <see cref="Apply"/>.
    /// </summary>
    public static AttemptOutcome Compute(AssessmentAttempt attempt, int passingPercent, IReadOnlyCollection<AssessmentResultBand> bands)
    {
        var sections = attempt.Sections.OrderBy(s => s.Order).Select(s =>
        {
            var questions = attempt.Questions.Where(q => q.AttemptSectionId == s.Id).ToList();
            var score = questions.Sum(q => q.Parts.Sum(p => p.AwardedPoints ?? 0));
            var max = questions.Sum(q => q.Points);
            var pct = Percent(score, max);
            var redLine = questions.Any(q => q.Parts.Any(p => p.RedLineFailed));
            var met = s.PassPercent is not int min || pct >= min;
            return new SectionOutcome(s.Id, score, max, pct, met, redLine);
        }).ToList();

        var total = sections.Sum(s => s.Score);
        var maxTotal = sections.Sum(s => s.MaxPoints);
        var percent = Percent(total, maxTotal);
        var redLineFailed = sections.Any(s => s.RedLineFailed);
        var passed = percent >= passingPercent && sections.All(s => s.MetMinimum) && !redLineFailed;
        var band = redLineFailed ? ForcedBand(bands) : BandFor(percent, bands);
        var correct = attempt.Questions.Count(q => q.Parts.Count > 0 && q.Parts.Sum(p => p.AwardedPoints ?? 0) >= q.Points);

        return new AttemptOutcome(total, maxTotal, percent, passed, redLineFailed, correct, sections, band);
    }

    /// <summary>Writes an outcome back onto the attempt (totals, sections, questions, band snapshot).</summary>
    public static void Apply(AssessmentAttempt attempt, AttemptOutcome outcome)
    {
        foreach (var q in attempt.Questions)
            q.AwardedPoints = q.Parts.All(p => p.AwardedPoints.HasValue) ? q.Parts.Sum(p => p.AwardedPoints!.Value) : null;
        foreach (var s in attempt.Sections)
        {
            var o = outcome.Sections.FirstOrDefault(x => x.SectionId == s.Id);
            if (o is null) continue;
            s.Score = o.Score;
            s.MaxPoints = o.MaxPoints;
            s.RedLineFailed = o.RedLineFailed;
        }
        attempt.TotalPoints = outcome.TotalPoints;
        attempt.MaxPoints = outcome.MaxPoints;
        attempt.ScorePercent = outcome.Percent;
        attempt.Passed = outcome.Passed;
        attempt.RedLineFailed = outcome.RedLineFailed;
        attempt.CorrectCount = outcome.CorrectQuestions;
        attempt.TotalCount = attempt.Questions.Count;
        attempt.BandLabel = outcome.Band?.Label;
        attempt.BandLabelEn = outcome.Band?.LabelEn;
        attempt.BandTone = outcome.Band?.Tone ?? (outcome.Passed ? AssessmentBandTone.Success : AssessmentBandTone.Danger);
        attempt.BandRequiresRetake = outcome.Band?.RequiresRetake ?? false;
    }

    /// <summary>Whole-percent bands: MinPercent ≤ p &lt; MaxPercent + 1 (the top band includes 100).</summary>
    public static AssessmentResultBand? BandFor(decimal percent, IReadOnlyCollection<AssessmentResultBand> bands)
    {
        if (bands.Count == 0) return null;
        var ordered = bands.OrderByDescending(b => b.MinPercent).ToList();
        return ordered.FirstOrDefault(b => percent >= b.MinPercent && (percent < b.MaxPercent + 1 || b.MaxPercent >= 100))
            ?? ordered.Last();
    }

    /// <summary>The band a red-line failure lands in: the lowest band that requires a retake, else the lowest band.</summary>
    public static AssessmentResultBand? ForcedBand(IReadOnlyCollection<AssessmentResultBand> bands) =>
        bands.Where(b => b.RequiresRetake).OrderBy(b => b.MinPercent).FirstOrDefault()
        ?? bands.OrderBy(b => b.MinPercent).FirstOrDefault();

    /// <summary>Bands must cover 0–100 with no gaps or overlaps (whole percents).</summary>
    public static List<BandIssue> ValidateBands(IReadOnlyCollection<(int Min, int Max)> bands)
    {
        var issues = new List<BandIssue>();
        foreach (var b in bands)
        {
            if (b.Min < 0 || b.Max > 100) issues.Add(new BandIssue(BandIssueKind.OutOfRange, b.Min));
            else if (b.Min > b.Max) issues.Add(new BandIssue(BandIssueKind.MinAboveMax, b.Min));
        }
        if (issues.Count > 0 || bands.Count == 0) return issues;

        var ordered = bands.OrderBy(b => b.Min).ThenBy(b => b.Max).ToList();
        if (ordered[0].Min != 0) issues.Add(new BandIssue(BandIssueKind.NotFromZero, ordered[0].Min));
        for (var i = 1; i < ordered.Count; i++)
        {
            var expected = ordered[i - 1].Max + 1;
            if (ordered[i].Min > expected) issues.Add(new BandIssue(BandIssueKind.Gap, expected));
            else if (ordered[i].Min < expected) issues.Add(new BandIssue(BandIssueKind.Overlap, ordered[i].Min));
        }
        if (ordered.Max(b => b.Max) != 100) issues.Add(new BandIssue(BandIssueKind.NotToHundred, ordered.Max(b => b.Max)));
        return issues;
    }

    /// <summary>
    /// Where the pass mark and the bands disagree: a band that does NOT require a retake but starts
    /// below the pass mark (e.g. pass 85 with «80–89 مقبول» → 80–84 fails), or a retake band that
    /// reaches the pass mark (passes, yet the band says retake). Surfaced as a warning, never "fixed".
    /// </summary>
    public static List<PassMarkConflict> PassMarkConflicts(int passingPercent, IEnumerable<(int Min, int Max, bool RequiresRetake, string Label)> bands)
    {
        var conflicts = new List<PassMarkConflict>();
        foreach (var b in bands.OrderBy(b => b.Min))
        {
            if (!b.RequiresRetake && b.Min < passingPercent)
                conflicts.Add(new PassMarkConflict(b.Min, Math.Min(b.Max, passingPercent - 1), false, b.Label));
            else if (b.RequiresRetake && b.Max >= passingPercent)
                conflicts.Add(new PassMarkConflict(Math.Max(b.Min, passingPercent), b.Max, true, b.Label));
        }
        return conflicts;
    }
}
