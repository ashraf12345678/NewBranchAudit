using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Http;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Audits (AuditsController) — the UI flow for a Supervisor submitting one.
// Merges the former SupervisorViewModels.cs with the QualityManager-only "full report with
// per-question answers" shape that used to live in QualityManagerViewModels.cs as a separate,
// near-duplicate view model.
//
// 2026-09-19: SelectBranchViewModel removed — a Supervisor can no longer freely pick a branch;
// Create is now reached only via a VisitId from one of their own, due Visits (see
// VisitsController), so there's nothing left to "select." ----

/// <summary>Branch and template are locked from the Visit that authorized this audit — nothing
/// on this form lets the supervisor change either (2026-09-19).</summary>
public class CreateAuditViewModel
{
    public int VisitId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public List<AnswerInputModel> Answers { get; set; } = new();
    public List<QuestionViewModel> Questions { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();

    // ---- 2026-10-09 — TEMPORARY «إعادة الزيارة» (AuditsController.Revisit renders this same view) ----

    /// <summary>True = the form edits the visit's existing audit and posts to Audits/Revisit.</summary>
    public bool IsRevisit { get; set; }

    /// <summary>Date of the visit being edited (shown in the edit banner).</summary>
    public DateTime? RevisitVisitDate { get; set; }

    /// <summary>Part of the local-draft key in edit mode: the audit id + when it was last saved, so an
    /// edit draft never mixes with a new-visit draft or outlives a later resubmit.</summary>
    public string? RevisitDraftStamp { get; set; }

    /// <summary>2026-10-09: set when a QualityManager edits a supervisor's visit (RevisitAnyVisit) —
    /// the supervisor the result stays credited to (edit banner); null for the supervisor's own revisit.</summary>
    public string? RevisitSupervisorName { get; set; }

    /// <summary>The audit being edited (revisit only) — the QM's «رجوع بدون تعديل» goes back to its Details.</summary>
    public int? RevisitAuditId { get; set; }

    /// <summary>Existing photos per question id, each removable on the form (kept ones post back as
    /// Answers[i].KeepAttachmentIds).</summary>
    public Dictionary<int, List<ExistingPhotoViewModel>> ExistingPhotos { get; set; } = new();
}

/// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة»: one saved AuditAnswerAttachment on the edit form.</summary>
public class ExistingPhotoViewModel
{
    public int Id { get; set; }
    public string Url { get; set; } = string.Empty;
}

public class AnswerInputModel
{
    public int QuestionId { get; set; }
    public bool IsChecked { get; set; }

    /// <summary>Only posted for a Count-type question (2026-09-19) — see QuestionViewModel.QuestionType.</summary>
    public int? CountValue { get; set; }
    public string? Notes { get; set; }

    /// <summary>2026-10-01: "تم التصحيح فورًا" checkbox + its optional "what was done" text. Only
    /// enabled on the form for a negative answer; the handler ignores both on a positive one.</summary>
    public bool CorrectedOnSite { get; set; }
    public string? CorrectionNote { get; set; }

    /// <summary>2026-10-01: up to <see cref="AuditUploadLimits.MaxPhotosPerQuestion"/> evidence
    /// photos per answer (was a single IFormFile). Create.cshtml keeps each question's selection
    /// in JS and rebuilds the input's FileList, so this is exactly what was left on screen.</summary>
    public List<IFormFile> Photos { get; set; } = new();

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة» only: ids of the existing photos left on the edit
    /// form (one hidden input per kept photo). Ignored on a normal submit.</summary>
    public List<int> KeepAttachmentIds { get; set; } = new();
}

/// <summary>2026-10-01: upload caps for the audit form (AuditsController.Create POST). Rendered
/// into Create.cshtml too, so the browser blocks an oversize submit before uploading anything;
/// AuditUploadSizeGuardAttribute is the server-side fallback. IIS's own request-filtering cap
/// for this path lives in web.config and must stay above MaxRequestBytes.</summary>
public static class AuditUploadLimits
{
    public const int MaxPhotosPerQuestion = 5;

    /// <summary>Whole multipart POST — 100 MB (the Kestrel/IIS default is ~28.6 MB).</summary>
    public const long MaxRequestBytes = 100L * 1024 * 1024;
}

public class QuestionViewModel
{
    public int Id { get; set; }
    public string Reference => BranchAudit.Domain.Entities.AuditQuestion.FormatReference(Id);
    public string Text { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public bool RequiresPhotoOnNegative { get; set; }

    /// <summary>QuestionType enum name ("YesNo"/"Count", 2026-09-19) — the Create view branches
    /// on this to render a numeric input instead of the Yes/No toggle.</summary>
    public string QuestionType { get; set; } = "YesNo";

    /// <summary>Only meaningful when QuestionType == "Count" — shown as a hint so the supervisor
    /// knows what a given count costs before submitting.</summary>
    public decimal? PointsPerUnit { get; set; }
    public decimal? MaxDeduction { get; set; }

    /// <summary>2026-10-09: for a Count question, what a count of 1 deducts (CountQuestionScoring).</summary>
    public decimal Weight { get; set; }
}

public class HistoryViewModel
{
    public List<VisitRow> Visits { get; set; } = new();
}

/// <summary>
/// "تقارير التدقيق" (Audits/Index, 2026-09-29 sidebar redesign) — every submitted audit, any
/// branch, for the ViewAnyVisit roles; filters are query-string GETs, 25 per page.
/// </summary>
public class AuditsIndexViewModel
{
    public List<AuditListRow> Rows { get; set; } = new();
    public int TotalCount { get; set; }
    public decimal? AverageScore { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; }
    public int PageCount => PageSize == 0 ? 1 : Math.Max(1, (TotalCount + PageSize - 1) / PageSize);

    public int? BranchId { get; set; }
    public string? SupervisorId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public bool HasFilters => BranchId.HasValue || !string.IsNullOrEmpty(SupervisorId) || From.HasValue || To.HasValue;

    public List<(int Id, string Name)> Branches { get; set; } = new();
    public List<(string Id, string Name)> Supervisors { get; set; } = new();
}

public class AuditListRow
{
    public int AuditId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    /// <summary>2026-10-02: false → the row shows a «غير محتسب» badge and is left out of AverageScore.</summary>
    public bool IncludeInScoring { get; set; } = true;
    public string SupervisorId { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public DateTime VisitDate { get; set; }
    public decimal TotalScore { get; set; }
}

public class VisitRow
{
    public int AuditId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public DateTime VisitDate { get; set; }
    public decimal TotalScore { get; set; }
}

/// <summary>
/// The audit report — one model for both AuditsController.Report (supervisor's own visit) and
/// AuditsController.Details (QualityManager, any visit), redesigned 2026-09-19 so both roles see
/// the same layout (score header, 3 stat cards, failed-by-category donut, failed-items table).
/// Only FAILED answers are listed — passing answers are not part of this report at all.
/// </summary>
public class AuditReportViewModel
{
    public int AuditId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;

    /// <summary>The branch's *current* manager (ApplicationUser.ManagedBranchId == the audit's
    /// branch) — not necessarily who managed it when the audit was submitted, since the
    /// relationship isn't historized. Null when the branch has no manager.</summary>
    public string? ManagerName { get; set; }
    public string? ManagerEmail { get; set; }
    public string? ManagerPhone { get; set; }
    public DateTime VisitDate { get; set; }
    public decimal TotalScore { get; set; }

    /// <summary>Tickets auto-generated from this audit's answers.</summary>
    public int GeneratedTicketsCount { get; set; }

    /// <summary>Number of answered questions in this audit (= the template's active questions at
    /// submission time — a submit requires an answer to every one).</summary>
    public int TotalItemsCount { get; set; }

    /// <summary>Failed answers whose question severity is High.</summary>
    public int CriticalViolationsCount { get; set; }

    public List<CategoryScoreRow> CategoryScores { get; set; } = new();

    /// <summary>Failed items per severity — High, Medium, Low, then "unspecified" if any (feeds the donut).</summary>
    public List<SeveritySlice> FailedBySeverity { get; set; } = new();
    public int FailedTotal => FailedBySeverity.Sum(s => s.Count);

    public List<FailedItemRow> FailedItems { get; set; } = new();

    /// <summary>Tickets generated from this audit (any status — the status badge shows which are still open).</summary>
    public List<ReportTicketRow> Tickets { get; set; } = new();

    public int ScorePercent => Math.Clamp((int)Math.Round(TotalScore), 0, 100);
    public string ScoreCssClass => ScoreRating.Of(TotalScore, 1).CssClass;
    public string ScoreBarCssClass => ScoreRating.Of(TotalScore, 1).BarCssClass;
}

/// <summary>One failed ("No" / count &gt; 0) answer in the report's detail table.</summary>
public class FailedItemRow
{
    public int QuestionId { get; set; }
    public string Reference => BranchAudit.Domain.Entities.AuditQuestion.FormatReference(QuestionId);
    public string CategoryName { get; set; } = string.Empty;
    public string QuestionText { get; set; } = string.Empty;

    /// <summary>The question's own SeverityLevel name ("Low"/"Medium"/"High"), null if the
    /// question has none set.</summary>
    public string? Severity { get; set; }

    /// <summary>QuestionType enum name ("YesNo"/"Count").</summary>
    public string QuestionType { get; set; } = "YesNo";
    public int? CountValue { get; set; }

    /// <summary>Points lost to this item. Count: AuditAnswer.CountDeduction as stored at submit time
    /// (2026-10-09, CountQuestionScoring); older rows: the old rule min(count × PointsPerUnit, MaxDeduction).
    /// YesNo: its weight's share of the Yes/No portion of the score (weight ÷ total Yes/No
    /// weight × 100) — the amount it took off the pre-Count-deduction base score.</summary>
    public decimal Deduction { get; set; }

    /// <summary>2026-10-09, Count only: how Deduction was reached, for the report's «الخصم: 3 × 10 = 30»
    /// pill. Null for YesNo, or when the question was edited since and its current values no longer
    /// give the stored number (then only the number is shown).</summary>
    public BranchAudit.Application.Audits.CountDeductionBreakdown? CountBreakdown { get; set; }

    public string? Notes { get; set; }
    public List<string> PhotoUrls { get; set; } = new();

    /// <summary>AuditAnswer.OccurrenceCount — how many times this question has failed at this
    /// branch, this audit included (set at submit time). Null on legacy rows = shown as "first time".</summary>
    public int? OccurrenceCount { get; set; }

    /// <summary>2026-10-01: fixed on the spot during the visit (AuditAnswer.CorrectedOnSite) — no ticket.</summary>
    public bool CorrectedOnSite { get; set; }
    public string? CorrectionNote { get; set; }

    /// <summary>2026-10-01: the ticket this answer generated (Ticket.SourceAuditAnswerId), if any.</summary>
    public ReportTicketRow? Ticket { get; set; }
}

public class CategoryScoreRow
{
    public string CategoryName { get; set; } = string.Empty;
    public decimal Score { get; set; }
}


/// <summary>A ticket auto-generated from this audit's answers, listed on the report.</summary>
public class ReportTicketRow
{
    public int Id { get; set; }
    public string TypeName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Severity { get; set; } = "Low";
    public string Status { get; set; } = "Open";

    // 2026-10-01: for the failed-items table's "الإجراء والمسؤول" column (matched back to its
    // answer by SourceAuditAnswerId). Department/DueDate are null unless someone set them later —
    // auto-generated tickets are created without either.
    public int? SourceAuditAnswerId { get; set; }
    public string? DepartmentName { get; set; }
    public DateTime? DueDate { get; set; }
}

/// <summary>One slice of the report's failed-items-by-severity donut.</summary>
public class SeveritySlice
{
    public string Label { get; set; } = string.Empty;
    public string Color { get; set; } = "#6b7280";
    public int Count { get; set; }
}

/// <summary>
/// The page model for AuditsController.Report/Details (2026-09-22, "Design B" live report).
/// Summary is only used for the page chrome around the report (breadcrumb text, title) — the
/// report card itself renders entirely from Design, the same ReportData class AuditPdfService
/// draws the PDF from (AuditPdfService.BuildReportData(includeImages: false)), so the on-screen
/// report and the downloaded PDF can't drift into two different designs.
/// </summary>
public class AuditReportPageViewModel
{
    public AuditReportViewModel Summary { get; set; } = null!;
    public ReportData Design { get; set; } = null!;

    /// <summary>2026-10-09 — TEMPORARY «إعادة الزيارة»: the visit id when the viewer may revisit it right
    /// now (switch on, own audit, no worked-on ticket — AuditsController.Report only); null hides the button.</summary>
    public int? RevisitVisitId { get; set; }
}
