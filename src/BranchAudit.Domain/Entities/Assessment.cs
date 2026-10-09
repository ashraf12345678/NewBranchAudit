using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-02: an exam (امتحان) built by the Quality Manager from the question bank and assigned to
/// users (for now Branch Managers only — assignments target a USER, so other roles can be added
/// later without changing the model). Exam scores never feed branch/visit scores or any audit chart.
/// Never hard-deleted: Status = Archived is its soft delete.
/// v2 (same day): the questions live in SECTIONS (each holds fixed picks and/or random rules — v1's
/// exam-level Source is gone), and the final % maps to a result BAND. Exam max = sum of section maxima.
/// </summary>
public class Assessment : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }

    /// <summary>Shown on the instructions screen before an attempt starts.</summary>
    public string? Instructions { get; set; }

    // ---- rules ----
    public int PassingPercent { get; set; } = 70;

    /// <summary>Null = untimed. Enforced on the server (AssessmentAttempt.DeadlineAt), not by the JS timer.</summary>
    public int? TimeLimitMinutes { get; set; }

    public int MaxAttempts { get; set; } = 1;

    /// <summary>Hours to wait after a failed attempt before the next one may start.</summary>
    public int CooldownHours { get; set; }

    // ---- display options ----
    public bool ShowAnswersAfterSubmit { get; set; }
    public bool ShuffleQuestionsAndOptions { get; set; }

    /// <summary>False = results wait for the Quality Manager's «اعتماد النتائج» (AssessmentAttempt.ResultReleasedAt).</summary>
    public bool ShowResultImmediately { get; set; } = true;

    // ---- lifecycle ----
    public AssessmentStatus Status { get; set; } = AssessmentStatus.Draft;
    public string CreatedByUserId { get; set; } = string.Empty;

    public ICollection<AssessmentSection> Sections { get; set; } = new List<AssessmentSection>();
    public ICollection<AssessmentResultBand> Bands { get; set; } = new List<AssessmentResultBand>();
    public ICollection<AssessmentFixedQuestion> FixedQuestions { get; set; } = new List<AssessmentFixedQuestion>();
    public ICollection<AssessmentCategoryRule> CategoryRules { get; set; } = new List<AssessmentCategoryRule>();
    public ICollection<AssessmentAssignment> Assignments { get; set; } = new List<AssessmentAssignment>();
}
