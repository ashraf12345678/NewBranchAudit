using System.Globalization;
using BranchAudit.Application.Audits;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Data for AuditPdfService, computed once from the same AuditReportViewModel the HTML report
/// uses. Kept separate from that view model because the PDF needs a few things pre-resolved that
/// the HTML view computes inline in Razor (colors as hex, image bytes instead of URLs, rating
/// word/color, category-deduction ranking) — same underlying numbers, just shaped for drawing
/// instead of for markup.
///
/// 2026-09-22, later the same day: also now the model for the LIVE report page
/// (Views/Audits/_AuditReportDesignB.cshtml), via AuditPdfService.BuildReportDataAsync(
/// includeImages: false) — so the screen view and the PDF pull the same computed presentation
/// (colors, rating word, severity/category/top-item ranking) from one place instead of two
/// diverging copies. The live view skips loading thumbnail bytes (includeImages: false) since it
/// can just render each photo's own Url directly instead of a data: URI.
///
/// 2026-09-22, later still: photo URLs/bytes now come from IReportImageService (a resized,
/// cached JPEG thumbnail — see its own doc comment for why: the live page was slow and PDF export
/// was failing in production with more than a few evidence photos, both traced to embedding/
/// transferring full original camera-resolution photos). FromAsync (renamed from the old
/// synchronous From — thumbnail generation needs I/O) is the only entry point now.
/// </summary>
public class ReportData
{
    public int AuditId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public string? ManagerName { get; set; }
    public string? ManagerEmail { get; set; }
    public string? ManagerPhone { get; set; }
    public string VisitDate { get; set; } = string.Empty;

    public string ScoreText { get; set; } = "0.0";
    public decimal ScorePercent { get; set; }
    public string RatingLabel { get; set; } = string.Empty;
    // Score tier label + colors — all from ScoreRating (2026-10-01; the thresholds live only there).
    // Same colors as the light-theme .score-good/-mid/-bad + .score-bar-* classes in site.css (the
    // report is always light). RatingColor = ring arc; the rest style the % text and rating pill.
    public string RatingColor { get; set; } = "#10B981";
    public string RatingTextColor { get; set; } = "#047857";
    public string RatingBgColor { get; set; } = "#D1FAE5";
    public string RatingBorderColor { get; set; } = "#A7F3D0";

    public int CriticalCount { get; set; }
    public int TicketsCount { get; set; }
    public int OpenTicketsCount { get; set; }
    public int TotalItems { get; set; }

    public List<PdfSeveritySlice> Severity { get; set; } = new();
    public int FailedTotal => Severity.Sum(s => s.Count);

    public List<PdfCategoryDeduction> Categories { get; set; } = new();
    public decimal TotalDeduction { get; set; }

    public List<PdfFailedRow> Failed { get; set; } = new();
    public List<PdfTicketRow> Tickets { get; set; } = new();
    public List<PdfPhotoSlot> Photos { get; set; } = new();

    // 2026-09-26: company logo (CompanySettings). All null = no logo → both renderers keep the
    // "شعار الشركة" placeholder. LogoUrl is for the live page; LogoPng/LogoSvg for the PDF.
    public string? LogoUrl { get; set; }
    public byte[]? LogoPng { get; set; }
    public string? LogoSvg { get; set; }

    // status colors, same scheme the source template defines under :root
    private const string Bad = "#DC2626";
    private const string BadBg = "#FDECEC";
    private const string Warn = "#D97706";
    private const string WarnBg = "#FEF3C7";
    private const string Low = "#475569";
    private const string LowBg = "#EEF1F5";
    private const string Info = "#1D4ED8";
    private const string InfoBg = "#E6EEFB";
    private const string Ok = "#16A34A";
    private const string OkBg = "#E3F5E9";

    public static async Task<ReportData> FromAsync(AuditReportViewModel r, IReportImageService imageService, bool includeImages)
    {
        var failed = r.FailedItems;
        var totalDeduction = failed.Sum(f => f.Deduction);

        // Tier from the same 1-decimal value ScoreText displays.
        var rating = ScoreRating.Of(r.TotalScore, 1);

        var severity = new List<PdfSeveritySlice>
        {
            new() { Label = UiText.T("عالية"), Color = Bad, Count = failed.Count(f => f.Severity == "High") },
            new() { Label = UiText.T("متوسطة"), Color = Warn, Count = failed.Count(f => f.Severity == "Medium") },
            new() { Label = UiText.T("منخفضة"), Color = "#64748B", Count = failed.Count(f => f.Severity == "Low") },
        };
        var unspecified = failed.Count(f => f.Severity is null);
        if (unspecified > 0)
            severity.Add(new PdfSeveritySlice { Label = UiText.T("غير محدد"), Color = "#CBD5E1", Count = unspecified });

        // Deduction per category, biggest first, capped at 5 rows (rest folded into "أخرى") so the
        // fixed-height panel on page 1 never overflows.
        var byCategory = failed
            .GroupBy(f => f.CategoryName)
            .Select(g => (Name: g.Key, Sum: g.Sum(x => x.Deduction)))
            .OrderByDescending(x => x.Sum)
            .ToList();
        if (byCategory.Count > 5)
        {
            var rest = byCategory.Skip(4).Sum(x => x.Sum);
            byCategory = byCategory.Take(4).Append((UiText.T("أخرى"), rest)).ToList();
        }

        var data = new ReportData
        {
            AuditId = r.AuditId,
            BranchName = r.BranchName,
            SupervisorName = r.SupervisorName,
            ManagerName = r.ManagerName,
            ManagerEmail = r.ManagerEmail,
            ManagerPhone = r.ManagerPhone,
            VisitDate = r.VisitDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ScoreText = r.TotalScore.ToString("0.0", CultureInfo.InvariantCulture),
            ScorePercent = Math.Clamp(r.TotalScore, 0, 100),
            RatingLabel = rating.Label,
            RatingColor = rating.RingColor,
            RatingTextColor = rating.TextColor,
            RatingBgColor = rating.BgColor,
            RatingBorderColor = rating.BorderColor,
            CriticalCount = r.CriticalViolationsCount,
            TicketsCount = r.GeneratedTicketsCount,
            OpenTicketsCount = r.Tickets.Count(t => t.Status != "Closed" && t.Status != "Rejected"),
            TotalItems = r.TotalItemsCount,
            Severity = severity,
            Categories = byCategory.Select(c => new PdfCategoryDeduction { Name = c.Name, Deduction = c.Sum }).ToList(),
            TotalDeduction = totalDeduction
        };

        var seq = 0;
        foreach (var f in failed)
        {
            seq++;
            var (sevLabel, sevColor, sevBg) = f.Severity switch
            {
                "High" => (UiText.T("خطورة عالية"), Bad, BadBg),
                "Medium" => (UiText.T("خطورة متوسطة"), Warn, WarnBg),
                "Low" => (UiText.T("خطورة منخفضة"), Low, LowBg),
                _ => ((string?)null, "", "")
            };

            var row = new PdfFailedRow
            {
                Seq = seq,
                Question = f.QuestionText,
                SeverityLabel = sevLabel,
                SeverityColor = sevColor,
                SeverityBg = sevBg,
                Notes = string.IsNullOrWhiteSpace(f.Notes) ? null : f.Notes.Trim()
            };

            // "العدد المرصود: {n}" — the number is drawn in red, so keep the localized text split
            // around it instead of one formatted string.
            if (f.QuestionType == "Count")
            {
                var parts = UiText.T("العدد المرصود: {0}", "\u0001").Split('\u0001');
                row.CountPrefix = parts[0];
                row.CountSuffix = parts.Length > 1 ? parts[1] : "";
                row.CountText = (f.CountValue ?? 0).ToString(CultureInfo.InvariantCulture);
                row.CountCalcText = CountCalcText(f);
            }

            // 2026-10-01 "الإجراء والمسؤول": first matching case wins — corrected on site, then a
            // generated ticket, otherwise an alert to the branch manager.
            if (f.CorrectedOnSite)
            {
                row.Action = FailedAction.Corrected;
                row.ActionLabel = UiText.T("تم التصحيح في الموقع");
                (row.ActionColor, row.ActionBg) = (Ok, OkBg);
                row.ActionSub = string.IsNullOrWhiteSpace(f.CorrectionNote) ? null : f.CorrectionNote.Trim();
            }
            else if (f.Ticket is { } t)
            {
                row.Action = FailedAction.Ticket;
                row.TicketId = t.Id;
                row.ActionLabel = UiText.T("تم إنشاء تذكرة رقم {0}", Isolate("#" + t.Id));
                (row.ActionColor, row.ActionBg) = (Info, InfoBg);
                var sub = new List<string>();
                if (!string.IsNullOrWhiteSpace(t.DepartmentName))
                    sub.Add(t.DepartmentName);
                if (t.DueDate.HasValue)
                    sub.Add(UiText.T("مهلة حتى {0}", Isolate(t.DueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));
                row.ActionSub = sub.Count == 0 ? null : string.Join(" · ", sub);
            }
            else
            {
                row.Action = FailedAction.Alert;
                row.ActionLabel = UiText.T("تنبيه لمدير الفرع");
                (row.ActionColor, row.ActionBg) = (Warn, WarnBg);
                row.ActionSub = UiText.T("متابعة في الزيارة القادمة");
            }

            // "التكرار": AuditAnswer.OccurrenceCount (this audit included). Null (legacy) = first time.
            var occurrence = f.OccurrenceCount ?? 1;
            if (occurrence <= 1)
            {
                row.RepeatLabel = UiText.T("أول مرة");
                (row.RepeatColor, row.RepeatBg) = (Low, LowBg);
            }
            else
            {
                row.IsRepeat = true;
                row.RepeatLabel = UiText.T("المرة {0}", occurrence);
                (row.RepeatColor, row.RepeatBg) = occurrence == 2 ? (Warn, WarnBg) : (Bad, BadBg);
            }

            data.Failed.Add(row);

            foreach (var url in f.PhotoUrls)
            {
                // Url below is a resized/cached thumbnail (IReportImageService), not the original
                // upload — see that service's doc comment for why (both the live page's load time
                // and PDF export were suffering from full camera-resolution photos). FullUrl keeps
                // the true original for the live page's "open full size" link; ImageBytes (PDF
                // only — includeImages: true) reads the same already-small thumbnail file, not the
                // original, so PDF generation embeds far less data too.
                var thumb = await imageService.GetThumbnailAsync(url, includeImages);
                data.Photos.Add(new PdfPhotoSlot
                {
                    Seq = seq,
                    Question = f.QuestionText,
                    Caption = string.IsNullOrWhiteSpace(f.Notes) ? null : f.Notes.Trim(),
                    Category = f.CategoryName,
                    Deduction = f.Deduction,
                    Url = thumb.Url,
                    FullUrl = url,
                    ImageBytes = thumb.Bytes
                });
            }
        }

        foreach (var t in r.Tickets)
        {
            var (sevColor, sevBg) = t.Severity switch { "High" => (Bad, BadBg), "Medium" => (Warn, WarnBg), _ => (Low, LowBg) };
            var sevLabel = t.Severity switch { "High" => UiText.T("عالية"), "Medium" => UiText.T("متوسطة"), _ => UiText.T("منخفضة") };
            var (statusLabel, statusColor, statusBg) = TicketStatusBadge(t.Status);

            data.Tickets.Add(new PdfTicketRow
            {
                Id = t.Id,
                Reference = "#" + t.Id,
                TypeName = t.TypeName,
                Description = t.Description ?? "-",
                SeverityLabel = sevLabel,
                SeverityColor = sevColor,
                SeverityBg = sevBg,
                StatusLabel = statusLabel,
                StatusColor = statusColor,
                StatusBg = statusBg
            });
        }

        return data;
    }

    /// <summary>Ticket status pill for the tickets table. (The failed-items table's ticket chip
    /// showed it too until 2026-10-01 later — the status now lives only in the tickets table.)</summary>
    private static (string Label, string Color, string Bg) TicketStatusBadge(string status) => status switch
    {
        "Open" => (UiText.T("مفتوحة"), Info, InfoBg),
        "InProgress" => (UiText.T("قيد المعالجة"), Warn, WarnBg),
        "Resolved" => (UiText.T("تم الحل"), Warn, WarnBg),
        "Reopened" => (UiText.T("أعيد فتحها"), Bad, BadBg),
        "Closed" => (UiText.T("مغلقة"), Ok, OkBg),
        _ => (UiText.T("مرفوضة"), Low, LowBg)
    };

    // LRI…PDI: keeps "#12" / a date in left-to-right order inside an Arabic sentence (browser and
    // QuestPDF both honor it — same as AuditPdfService.Ltr).
    private static string Isolate(string s) => "⁦" + s + "⁩";

    /// <summary>2026-10-09: the Count item's «الخصم: …» pill — how its points were reached
    /// (FailedItemRow.CountBreakdown, CountQuestionScoring), or just the stored number when the
    /// formula can't be shown any more.</summary>
    private static string CountCalcText(FailedItemRow f)
    {
        static string N(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        var b = f.CountBreakdown;
        return b?.Kind switch
        {
            CountDeductionKind.FirstUnit => UiText.T("الخصم: {0} = وزن السؤال {1}", Isolate("1"), Isolate(N(b.Weight))),
            CountDeductionKind.PerUnit => UiText.T("الخصم: {0}", Isolate($"{b.Count} × {N(b.PerUnit)} = {N(b.Deduction)}")),
            CountDeductionKind.Capped => UiText.T("الخصم: {0} — حد أقصى {1}", Isolate($"{b.Count} × {N(b.PerUnit)} = {N(b.Count * b.PerUnit)}"), Isolate(N(b.Deduction))),
            _ => UiText.T("الخصم: {0}", Isolate(N(f.Deduction)))
        };
    }
}

public class PdfSeveritySlice
{
    public string Label { get; set; } = string.Empty;
    public string Color { get; set; } = "#6b7280";
    public int Count { get; set; }
}

public class PdfCategoryDeduction
{
    public string Name { get; set; } = string.Empty;
    public decimal Deduction { get; set; }
}

public enum FailedAction { Alert, Ticket, Corrected }

/// <summary>One row of the failed-items table (redesigned 2026-10-01: # | معيار الجودة |
/// الإجراء والمسؤول | التكرار — the "المرصود"/deduction columns and the total row are gone; the
/// deduction is still in FailedItemRow for the other sections).</summary>
public class PdfFailedRow
{
    public int Seq { get; set; }
    public string Question { get; set; } = string.Empty;
    public string? SeverityLabel { get; set; }
    public string SeverityColor { get; set; } = string.Empty;
    public string SeverityBg { get; set; } = string.Empty;

    /// <summary>Count questions only: the "العدد المرصود: {n}" pill, split around the number
    /// (CountText, drawn in red). Null for a Yes/No question.</summary>
    public string? CountText { get; set; }
    public string CountPrefix { get; set; } = string.Empty;
    public string CountSuffix { get; set; } = string.Empty;

    /// <summary>2026-10-09, Count only: «الخصم: 3 × 10 = 30» / «الخصم: 1 = وزن السؤال 15» /
    /// «الخصم: 6 × 10 = 60 — حد أقصى 50». Null for a Yes/No question.</summary>
    public string? CountCalcText { get; set; }

    public string? Notes { get; set; }

    // "الإجراء والمسؤول": colored chip with a leading icon (ReportIcons.ForAction) and a muted sub-line.
    public FailedAction Action { get; set; }
    public string ActionLabel { get; set; } = string.Empty;
    public string ActionColor { get; set; } = string.Empty;
    public string ActionBg { get; set; } = string.Empty;
    public string? ActionSub { get; set; }
    public int? TicketId { get; set; }

    // "التكرار" pill; IsRepeat = draw the ↻ icon before the label.
    public bool IsRepeat { get; set; }
    public string RepeatLabel { get; set; } = string.Empty;
    public string RepeatColor { get; set; } = string.Empty;
    public string RepeatBg { get; set; } = string.Empty;
}

public class PdfTicketRow
{
    /// <summary>Raw ticket id (2026-09-22, added for the live view's "Tickets/Details" link) — Reference is the "#123" display form.</summary>
    public int Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string SeverityLabel { get; set; } = string.Empty;
    public string SeverityColor { get; set; } = string.Empty;
    public string SeverityBg { get; set; } = string.Empty;
    public string StatusLabel { get; set; } = string.Empty;
    public string StatusColor { get; set; } = string.Empty;
    public string StatusBg { get; set; } = string.Empty;
}

public class PdfPhotoSlot
{
    public int Seq { get; set; }
    public string Question { get; set; } = string.Empty;

    /// <summary>Photo caption (PDF 2026-09-26, live page too since 2026-09-29): ONLY the supervisor's free-text note for this answer
    /// (AuditAnswer.Notes, trimmed); null when there is none — both then show a muted "لا توجد
    /// ملاحظة من المشرف" instead (no question-text fallback, per the user). (Question is no longer shown
    /// on either since 2026-09-29.)</summary>
    public string? Caption { get; set; }
    public string Category { get; set; } = string.Empty;
    public decimal Deduction { get; set; }

    /// <summary>A resized/cached thumbnail URL (IReportImageService), not the original upload —
    /// what the live view's &lt;img src&gt; and the PDF's embedded bytes both use.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>The true original /uploads/audit-attachments/... URL — only used for the live
    /// view's "open full size" link, never embedded/transferred by default.</summary>
    public string FullUrl { get; set; } = string.Empty;
    public byte[]? ImageBytes { get; set; }
}
