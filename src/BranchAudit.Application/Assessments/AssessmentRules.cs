using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Assessments;

/// <summary>
/// 2026-10-02: Employee Assessments — the assignment/time rules shared by every screen (one place,
/// SQL-translatable where it is an IQueryable extension). Grading and the final computation live in
/// <see cref="AssessmentScoring"/> (v2). Exam scores never feed any audit/branch score.
/// </summary>
public static class AssessmentRules
{
    /// <summary>Seconds a save/submit is still accepted after DeadlineAt (network latency, clock drift).</summary>
    public const int DeadlineGraceSeconds = 30;

    /// <summary>Reminder / «مطلوب منك النهارده» window: due within this many days.</summary>
    public const int SoonDays = 2;

    /// <summary>Training task created for a retake band / red-line failure is due in this many days.</summary>
    public const int TrainingTaskDays = 7;

    /// <summary>
    /// An assignment is "open" (still required from its user): not cancelled, no passed submitted
    /// attempt, and submitted attempts &lt; MaxAttempts. Includes overdue ones (still takeable, late)
    /// and ones not available yet (a recurring follow-up before AvailableFrom). Passed is only ever
    /// true on a graded attempt, so an attempt waiting for grading keeps the assignment open.
    /// </summary>
    public static IQueryable<AssessmentAssignment> Open(this IQueryable<AssessmentAssignment> assignments) =>
        assignments.Where(a => a.CancelledAt == null
            && !a.Attempts.Any(t => t.SubmittedAt != null && t.Passed)
            && a.Attempts.Count(t => t.SubmittedAt != null) < a.Assessment.MaxAttempts);

    /// <summary>In-memory twin of <see cref="Open"/>.</summary>
    public static bool IsOpen(bool cancelled, bool anyPassed, int submittedCount, int maxAttempts) =>
        !cancelled && !anyPassed && submittedCount < maxAttempts;

    /// <summary>Months between two occurrences of a recurring assignment (0 = not recurring).</summary>
    public static int PeriodMonths(AssessmentRecurrence recurrence) => recurrence switch
    {
        AssessmentRecurrence.Monthly => 1,
        AssessmentRecurrence.Quarterly => 3,
        AssessmentRecurrence.SemiAnnual => 6,
        AssessmentRecurrence.Annual => 12,
        _ => 0
    };
}
