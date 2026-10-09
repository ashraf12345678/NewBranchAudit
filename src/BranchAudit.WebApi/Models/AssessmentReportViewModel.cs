using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// 2026-10-03: the one-page «ملخص تنفيذي — نتيجة تقييم» of one graded attempt (mockup
/// docs/design/assessments/print/print-B-executive.png). Built by Services/AssessmentReportBuilder from the
/// attempt snapshots; drawn by Services/AssessmentReportPdfService (QuestPDF download — the first, HTML print
/// version of the same day was replaced).
/// </summary>
public class AssessmentReportViewModel
{
    public int AttemptId { get; set; }

    /// <summary>True while manual parts still wait for grading — nothing else is filled in.</summary>
    public bool IsPending { get; set; }

    /// <summary>ASM-{yyyy}-{attemptId:0000}, yyyy = the submit year (stable across downloads).</summary>
    public string ReferenceNumber { get; set; } = string.Empty;

    // ---- company (CompanySettings first, then appsettings «Company») ----
    public string? CompanyName { get; set; }

    /// <summary>Null when no logo file exists — the header then shows the name only.</summary>
    public string? CompanyLogoUrl { get; set; }

    /// <summary>CompanySettings.WatermarkUrl (the report watermark the admin uploaded) when its file exists, else the logo.</summary>
    public string? WatermarkImageUrl { get; set; }

    /// <summary>Company:WatermarkText, already localized.</summary>
    public string? WatermarkText { get; set; }

    // ---- hero ----
    public string TakerName { get; set; } = string.Empty;
    public string? BranchName { get; set; }
    public string ExamName { get; set; } = string.Empty;

    /// <summary>Exam date = submit time in business (Cairo) time — also the download file name's date.</summary>
    public DateTime SubmittedAtLocal { get; set; }
    public int AttemptNumber { get; set; }
    public int MaxAttempts { get; set; }
    public int PassingPercent { get; set; }
    public decimal ScorePercent { get; set; }
    public bool Passed { get; set; }
    public string? BandLabel { get; set; }
    public AssessmentBandTone BandTone { get; set; }
    public bool BandRequiresRetake { get; set; }
    public string? BandDescription { get; set; }

    // ---- body ----
    public List<ReportSectionRow> Sections { get; set; } = new();
    public List<ReportSectionRow> Strengths { get; set; } = new();
    public List<ReportSectionRow> Weaknesses { get; set; } = new();
    public List<ResultRedLineItem> RedLines { get; set; } = new();
    public List<ResultBandCard> Bands { get; set; } = new();

    /// <summary>The grader's overall comment, or a sentence generated from the band and the weak sections.</summary>
    public string Recommendation { get; set; } = string.Empty;

    /// <summary>Submit time + CooldownHours (business time) — only when a retake is required and attempts remain.</summary>
    public DateTime? RetakeAvailableAtLocal { get; set; }

    // ---- signatures / footer ----
    public string SignerName { get; set; } = string.Empty;
    public DateTime IssuedAtLocal { get; set; }
}

public class ReportSectionRow
{
    public string Name { get; set; } = string.Empty;
    public decimal Score { get; set; }
    public decimal MaxPoints { get; set; }
    public decimal Percent { get; set; }
    public bool RedLineFailed { get; set; }

    /// <summary>Bar colour: ≥90 green · ≥80 blue · ≥70 amber · else red; a failed red line is always red.</summary>
    public AssessmentBandTone Tone => RedLineFailed ? AssessmentBandTone.Danger
        : Percent >= 90 ? AssessmentBandTone.Success
        : Percent >= 80 ? AssessmentBandTone.Info
        : Percent >= 70 ? AssessmentBandTone.Warning
        : AssessmentBandTone.Danger;
}
