using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02: one try at an assigned exam. Starting it snapshots the drawn sections, questions,
/// parts, options and rubric items (AssessmentAttemptSection/Question/Part/Option/RubricItem);
/// grading, grading screens, results and reviews read ONLY the snapshot. Times are UTC instants.
/// v2: points-based scoring with manual grading and statuses (InProgress → AwaitingGrading → Graded →
/// Released); the final numbers are computed by Application/Assessments/AssessmentScoring.
/// </summary>
public class AssessmentAttempt : BaseEntity
{
    public int AssignmentId { get; set; }
    public AssessmentAssignment Assignment { get; set; } = null!;

    /// <summary>1-based; unique per assignment, so a second concurrent "start" fails instead of duplicating.</summary>
    public int AttemptNumber { get; set; }

    public AssessmentAttemptStatus Status { get; set; } = AssessmentAttemptStatus.InProgress;

    public DateTime StartedAt { get; set; }

    /// <summary>StartedAt + the exam's time limit; null = untimed. Server-side truth for the timer.</summary>
    public DateTime? DeadlineAt { get; set; }

    public DateTime? SubmittedAt { get; set; }

    /// <summary>Graded by the server because the deadline passed (timer hit 0 / browser closed).</summary>
    public bool AutoSubmitted { get; set; }

    /// <summary>Question the taker was on (0-based), restored on resume.</summary>
    public int CurrentIndex { get; set; }

    // ---- result (final once Graded; while AwaitingGrading TotalPoints = the auto-graded points so far) ----
    /// <summary>Questions that got their full points / questions in the attempt.</summary>
    public int CorrectCount { get; set; }
    public int TotalCount { get; set; }

    public decimal TotalPoints { get; set; }
    public decimal MaxPoints { get; set; }

    /// <summary>TotalPoints / MaxPoints × 100, 1 decimal.</summary>
    public decimal ScorePercent { get; set; }

    /// <summary>% ≥ PassingPercent AND every section minimum met AND no red-line failure. False until Graded.</summary>
    public bool Passed { get; set; }

    /// <summary>At least one red-line part was failed (forces the lowest retake band).</summary>
    public bool RedLineFailed { get; set; }

    // ---- result band (snapshot of the band reached, so a later band edit can't relabel it) ----
    public string? BandLabel { get; set; }
    public string? BandLabelEn { get; set; }
    public AssessmentBandTone BandTone { get; set; } = AssessmentBandTone.Success;
    public bool BandRequiresRetake { get; set; }

    // ---- manual grading ----
    /// <summary>«تعليق للمدير (يظهر في النتيجة)».</summary>
    public string? GraderComment { get; set; }
    public string? GradedByUserId { get; set; }
    public DateTime? GradedAt { get; set; }

    /// <summary>When the result became visible to the taker (status Released). Null = not yet.</summary>
    public DateTime? ResultReleasedAt { get; set; }

    /// <summary>The training task created on release for a retake band / red-line failure — stored so it is never duplicated.</summary>
    public int? TrainingTaskId { get; set; }
    public WorkTask? TrainingTask { get; set; }

    public bool IsSubmitted => SubmittedAt.HasValue;

    public ICollection<AssessmentAttemptSection> Sections { get; set; } = new List<AssessmentAttemptSection>();
    public ICollection<AssessmentAttemptQuestion> Questions { get; set; } = new List<AssessmentAttemptQuestion>();
}
