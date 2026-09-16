using BranchAudit.Domain.Entities;
using Microsoft.AspNetCore.Http;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Visits (VisitsController) — a Visit is what the domain calls an Audit:
// a Supervisor's visit to a branch. Merges the former SupervisorViewModels.cs with the
// QualityManager-only "full report with per-question answers" shape that used to live in
// QualityManagerViewModels.cs as a separate, near-duplicate view model. ----

public class SelectBranchViewModel
{
    public List<Branch> Branches { get; set; } = new();
    public List<AuditTemplate> Templates { get; set; } = new();

    /// <summary>
    /// Branches (among Branches above) that already had a visit today, by any supervisor —
    /// SubmitAuditCommandHandler enforces this server-side too; this is just so the form can
    /// grey them out instead of letting the supervisor fill the whole checklist only to be
    /// rejected.
    /// </summary>
    public HashSet<int> VisitedTodayBranchIds { get; set; } = new();
}

public class CreateAuditViewModel
{
    public int BranchId { get; set; }
    public int TemplateId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public List<AnswerInputModel> Answers { get; set; } = new();
    public List<QuestionViewModel> Questions { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class AnswerInputModel
{
    public int QuestionId { get; set; }
    public bool IsChecked { get; set; }
    public string? Notes { get; set; }
    public IFormFile? Photo { get; set; }
}

public class QuestionViewModel
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public bool RequiresPhotoOnNegative { get; set; }
}

public class HistoryViewModel
{
    public List<VisitRow> Visits { get; set; } = new();
}

public class VisitRow
{
    public int AuditId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public DateTime VisitDate { get; set; }
    public decimal TotalScore { get; set; }
}

/// <summary>Supervisor-facing report for their own visit — VisitsController.Report.</summary>
public class AuditReportViewModel
{
    public string BranchName { get; set; } = string.Empty;
    public DateTime VisitDate { get; set; }
    public decimal TotalScore { get; set; }
    public int GeneratedTicketsCount { get; set; }
    public List<CategoryScoreRow> CategoryScores { get; set; } = new();

    public string ScoreCssClass => TotalScore >= 85 ? "score-good" : TotalScore >= 60 ? "score-mid" : "score-bad";
}

/// <summary>
/// QualityManager-facing report for any branch's visit — VisitsController.Details. Same
/// underlying Audit as AuditReportViewModel above, just with the per-question answer detail
/// a QualityManager is allowed to drill into and a Supervisor's own report never showed.
/// </summary>
public class VisitDetailsViewModel
{
    public string BranchName { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public DateTime VisitDate { get; set; }
    public decimal TotalScore { get; set; }
    public int GeneratedTicketsCount { get; set; }
    public List<CategoryScoreRow> CategoryScores { get; set; } = new();
    public List<AuditAnswerDetailRow> Answers { get; set; } = new();

    public string ScoreCssClass => TotalScore >= 85 ? "score-good" : TotalScore >= 60 ? "score-mid" : "score-bad";
}

public class CategoryScoreRow
{
    public string CategoryName { get; set; } = string.Empty;
    public decimal Score { get; set; }
}

public class AuditAnswerDetailRow
{
    public string CategoryName { get; set; } = string.Empty;
    public string QuestionText { get; set; } = string.Empty;
    public bool IsChecked { get; set; }
    public string? Notes { get; set; }
    public List<string> PhotoUrls { get; set; } = new();
}
