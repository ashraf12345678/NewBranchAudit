using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>Where one assignment stands, from its user's point of view.</summary>
public enum AssignmentState
{
    /// <summary>Recurring follow-up not open yet (AvailableFrom in the future) — «قادم».</summary>
    Upcoming,
    /// <summary>Open, no attempt yet — «ابدأ الامتحان».</summary>
    NotStarted,
    /// <summary>An unsubmitted attempt is running — «كمّل الامتحان».</summary>
    InProgress,
    /// <summary>The latest submitted attempt waits for the Quality Manager (manual grading — see
    /// AssignmentProgress.LatestSubmitted.IsAwaitingGrading — or the release).</summary>
    PendingRelease,
    Passed,
    /// <summary>Failed and attempts are left (maybe after a cooldown) — «إعادة المحاولة».</summary>
    FailedCanRetry,
    /// <summary>Failed with no attempts left.</summary>
    Failed,
    Cancelled
}

public sealed class AttemptBrief
{
    public int Id { get; init; }
    public int AttemptNumber { get; init; }
    public AssessmentAttemptStatus Status { get; init; }
    public string? BandLabel { get; init; }
    public string? BandLabelEn { get; init; }
    public AssessmentBandTone BandTone { get; init; }
    public bool RedLineFailed { get; init; }
    public DateTime StartedAt { get; init; }
    public DateTime? DeadlineAt { get; init; }
    public DateTime? SubmittedAt { get; init; }
    public bool AutoSubmitted { get; init; }
    public decimal ScorePercent { get; init; }
    public int CorrectCount { get; init; }
    public int TotalCount { get; init; }
    public bool Passed { get; init; }
    public DateTime? ResultReleasedAt { get; init; }
    public bool IsSubmitted => SubmittedAt.HasValue;
    public bool IsReleased => ResultReleasedAt.HasValue;
    public bool IsAwaitingGrading => Status == AssessmentAttemptStatus.AwaitingGrading;
    public string? Band => BandLabel is null ? null : UiLanguage.Pick(BandLabel, BandLabelEn);
}

/// <summary>
/// 2026-10-02: one assignment + its exam's rules + its attempts, loaded in ONE query
/// (<see cref="AssessmentProgress.Query"/>), with every derived state the screens need computed in
/// one place: «تقييماتي», the BranchHome card, «مطلوب منك النهارده», the exam start screen and the
/// QM results table all read this — so "can I start?", "late?", "pending release?" have one answer.
/// </summary>
public sealed class AssignmentProgress
{
    public int Id { get; init; }
    public int AssessmentId { get; init; }
    public string ExamName { get; init; } = string.Empty;
    public string? Instructions { get; init; }
    public string AssignedToUserId { get; init; } = string.Empty;
    public string AssignedByUserId { get; init; } = string.Empty;
    public int? BranchIdSnapshot { get; init; }
    public string? BranchName { get; init; }
    public DateOnly DueDate { get; init; }
    public DateOnly AvailableFrom { get; init; }
    public AssessmentRecurrence Recurrence { get; init; }
    public bool ReminderEnabled { get; init; }
    public DateTime? ReminderSentAt { get; init; }
    public DateTime? CancelledAt { get; init; }
    public DateTime CreatedAt { get; init; }

    public int PassingPercent { get; init; }
    public int? TimeLimitMinutes { get; init; }
    public int MaxAttempts { get; init; }
    public int CooldownHours { get; init; }
    public bool ShowAnswersAfterSubmit { get; init; }
    public bool ShowResultImmediately { get; init; }
    public AssessmentStatus ExamStatus { get; init; }

    /// <summary>Fixed picks + the random rules' counts (what one attempt will hold, at most).</summary>
    public int QuestionCount { get; init; }

    /// <summary>Exam max points (fixed picks' points + rules' count × points).</summary>
    public decimal MaxPoints { get; init; }

    public List<AttemptBrief> Attempts { get; init; } = new();

    // ---- derived ----
    public IEnumerable<AttemptBrief> Submitted => Attempts.Where(a => a.IsSubmitted);
    public int SubmittedCount => Attempts.Count(a => a.IsSubmitted);
    public AttemptBrief? Running => Attempts.FirstOrDefault(a => !a.IsSubmitted);
    public AttemptBrief? LatestSubmitted => Submitted.OrderByDescending(a => a.AttemptNumber).FirstOrDefault();

    /// <summary>Best GRADED attempt (QM view — released or not; an attempt awaiting grading has no score yet).</summary>
    public AttemptBrief? Best => Submitted.Where(a => !a.IsAwaitingGrading).OrderByDescending(a => a.ScorePercent).ThenBy(a => a.AttemptNumber).FirstOrDefault();

    /// <summary>Best attempt the taker may see.</summary>
    public AttemptBrief? BestReleased => Submitted.Where(a => a.IsReleased).OrderByDescending(a => a.ScorePercent).ThenBy(a => a.AttemptNumber).FirstOrDefault();

    public bool IsCancelled => CancelledAt.HasValue;
    public bool AnyPassed => Submitted.Any(a => a.Passed);
    public bool IsOpen => AssessmentRules.IsOpen(IsCancelled, AnyPassed, SubmittedCount, MaxAttempts);
    public bool IsCompleted => !IsCancelled && !IsOpen;
    public bool IsAvailable(DateOnly today) => AvailableFrom <= today;

    /// <summary>Open and past its due date (still takeable — shown as «متأخر»).</summary>
    public bool IsLate(DateOnly today) => IsOpen && DueDate < today;

    /// <summary>UTC instant the next attempt may start after a failed one (cooldown).</summary>
    public DateTime? RetryAt => LatestSubmitted is { Passed: false, SubmittedAt: { } at } && CooldownHours > 0
        ? at.AddHours(CooldownHours)
        : null;

    public AssignmentState State(DateOnly today, DateTime utcNow)
    {
        if (IsCancelled) return AssignmentState.Cancelled;
        if (Running is not null) return AssignmentState.InProgress;
        var latest = LatestSubmitted;
        if (latest is not null && !latest.IsReleased) return AssignmentState.PendingRelease;
        if (AnyPassed) return AssignmentState.Passed;
        if (latest is not null) return SubmittedCount < MaxAttempts ? AssignmentState.FailedCanRetry : AssignmentState.Failed;
        return IsAvailable(today) ? AssignmentState.NotStarted : AssignmentState.Upcoming;
    }

    /// <summary>Null when an attempt may start right now; otherwise why not (localized).</summary>
    public string? StartBlockedReason(DateOnly today, DateTime utcNow)
    {
        if (IsCancelled) return UiText.T("الامتحان ده اتلغى.");
        if (!IsAvailable(today)) return UiText.T("الامتحان هيتفتح يوم {0}.", AvailableFrom.ToString("yyyy-MM-dd"));
        // before AnyPassed, so an unreleased result is never revealed through this message
        if (LatestSubmitted is { IsReleased: false } pending)
            return pending.IsAwaitingGrading ? UiText.T("امتحانك اتسلّم وبانتظار تصحيح مدير الجودة.") : UiText.T("نتيجتك بانتظار اعتماد مدير الجودة.");
        if (AnyPassed) return UiText.T("إنت نجحت في الامتحان ده بالفعل.");
        if (SubmittedCount >= MaxAttempts) return UiText.T("خلصت كل المحاولات المتاحة.");
        if (RetryAt is { } retry && retry > utcNow)
        {
            var hours = (int)Math.Ceiling((retry - utcNow).TotalHours);
            return UiText.T("تقدر تعيد بعد {0} ساعة.", hours);
        }
        return null;
    }
}

public static class AssessmentProgress
{
    /// <summary>
    /// One SQL query for any set of assignments (filter first, then call this). Attempts come
    /// along as a nested collection (EF split into a single LEFT JOIN), never per row.
    /// </summary>
    public static async Task<List<AssignmentProgress>> LoadAsync(IQueryable<AssessmentAssignment> assignments, CancellationToken ct = default)
    {
        var rows = await assignments
            .Select(a => new
            {
                a.Id,
                a.AssessmentId,
                ExamName = UiLanguage.IsEnglish && a.Assessment.NameEn != null ? a.Assessment.NameEn : a.Assessment.Name,
                a.Assessment.Instructions,
                a.AssignedToUserId,
                a.AssignedByUserId,
                a.BranchIdSnapshot,
                BranchName = a.BranchSnapshot == null ? null : (UiLanguage.IsEnglish && a.BranchSnapshot.NameEn != null ? a.BranchSnapshot.NameEn : a.BranchSnapshot.Name),
                a.DueDate,
                a.AvailableFrom,
                a.Recurrence,
                a.ReminderEnabled,
                a.ReminderSentAt,
                a.CancelledAt,
                a.CreatedAt,
                a.Assessment.PassingPercent,
                a.Assessment.TimeLimitMinutes,
                a.Assessment.MaxAttempts,
                a.Assessment.CooldownHours,
                a.Assessment.ShowAnswersAfterSubmit,
                a.Assessment.ShowResultImmediately,
                ExamStatus = a.Assessment.Status,
                FixedCount = a.Assessment.FixedQuestions.Count(),
                RuleSum = a.Assessment.CategoryRules.Sum(r => (int?)r.Count) ?? 0,
                FixedPoints = a.Assessment.FixedQuestions.Sum(f => (decimal?)f.Question.Points) ?? 0,
                RulePoints = a.Assessment.CategoryRules.Sum(r => (decimal?)(r.Count * r.QuestionPoints)) ?? 0,
                Attempts = a.Attempts.Select(t => new AttemptBrief
                {
                    Id = t.Id,
                    AttemptNumber = t.AttemptNumber,
                    Status = t.Status,
                    BandLabel = t.BandLabel,
                    BandLabelEn = t.BandLabelEn,
                    BandTone = t.BandTone,
                    RedLineFailed = t.RedLineFailed,
                    StartedAt = t.StartedAt,
                    DeadlineAt = t.DeadlineAt,
                    SubmittedAt = t.SubmittedAt,
                    AutoSubmitted = t.AutoSubmitted,
                    ScorePercent = t.ScorePercent,
                    CorrectCount = t.CorrectCount,
                    TotalCount = t.TotalCount,
                    Passed = t.Passed,
                    ResultReleasedAt = t.ResultReleasedAt
                }).ToList()
            })
            .AsSplitQuery()
            .ToListAsync(ct);

        return rows.Select(r => new AssignmentProgress
        {
            Id = r.Id,
            AssessmentId = r.AssessmentId,
            ExamName = r.ExamName,
            Instructions = r.Instructions,
            AssignedToUserId = r.AssignedToUserId,
            AssignedByUserId = r.AssignedByUserId,
            BranchIdSnapshot = r.BranchIdSnapshot,
            BranchName = r.BranchName,
            DueDate = r.DueDate,
            AvailableFrom = r.AvailableFrom,
            Recurrence = r.Recurrence,
            ReminderEnabled = r.ReminderEnabled,
            ReminderSentAt = r.ReminderSentAt,
            CancelledAt = r.CancelledAt,
            CreatedAt = r.CreatedAt,
            PassingPercent = r.PassingPercent,
            TimeLimitMinutes = r.TimeLimitMinutes,
            MaxAttempts = r.MaxAttempts,
            CooldownHours = r.CooldownHours,
            ShowAnswersAfterSubmit = r.ShowAnswersAfterSubmit,
            ShowResultImmediately = r.ShowResultImmediately,
            ExamStatus = r.ExamStatus,
            QuestionCount = r.FixedCount + r.RuleSum,
            MaxPoints = r.FixedPoints + r.RulePoints,
            Attempts = r.Attempts.OrderBy(t => t.AttemptNumber).ToList()
        }).ToList();
    }

    public static Task<List<AssignmentProgress>> ForUserAsync(IApplicationDbContext context, string userId, CancellationToken ct = default) =>
        LoadAsync(context.AssessmentAssignments.Where(a => a.AssignedToUserId == userId && a.CancelledAt == null), ct);

    /// <summary>Remaining whole seconds before the deadline (never negative); null = untimed.</summary>
    public static int? RemainingSeconds(DateTime? deadlineUtc, DateTime utcNow) =>
        deadlineUtc is { } d ? (int)Math.Max(0, Math.Floor((d - utcNow).TotalSeconds)) : null;

    /// <summary>"14:20" (mm:ss, or h:mm:ss) for a duration.</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{(int)span.TotalMinutes}:{span.Seconds:00}";
    }

    /// <summary>Business-local date text, e.g. «15 أكتوبر».</summary>
    public static string DayMonth(DateOnly date) => date.ToString("d MMMM", BranchAudit.WebApi.Models.QmDashboardFormat.DisplayCulture);

    public static string DayMonth(DateTime utc) => DayMonth(DateOnly.FromDateTime(AppClock.ToBusinessTime(utc)));
}
