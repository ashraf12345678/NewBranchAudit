using System.Globalization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using Image = QuestPDF.Infrastructure.Image;

namespace BranchAudit.WebApi.Services;

/// <summary>2026-10-09: what the «زيارة مجمّعة» cover page shows (VisitGroupsController.ExportPdf builds it).</summary>
public sealed class GroupPdfCover
{
    public int GroupId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string VisitDate { get; set; } = string.Empty;

    /// <summary>VisitGroup.CombinedScore — null = no included part counts toward scoring.</summary>
    public decimal? CombinedScore { get; set; }
    public bool IsPartial { get; set; }
    public string? ClosedText { get; set; }
    public int CompletedParts { get; set; }
    public List<GroupPdfPart> Parts { get; set; } = new();
}

public sealed class GroupPdfPart
{
    public string TemplateName { get; set; } = string.Empty;
    public string SupervisorName { get; set; } = string.Empty;
    public string StatusLabel { get; set; } = string.Empty;
    public decimal? Score { get; set; }
    public bool IncludeInScoring { get; set; } = true;
}

/// <summary>
/// 2026-10-09: «زيارة مجمّعة» combined PDF — a cover page (combined score, partial flag, each template's
/// score + inspector), then every submitted part's own report exactly as its single PDF draws it
/// (ReportPages, same Design B colors, same pagination rules — CLAUDE.md rule 8). The cover reuses the
/// report's own building blocks (Gauge, MetaRow, Th/Td, SectionTitle, Logo) so it can't drift from them.
/// </summary>
public partial class AuditPdfService
{
    public async Task<byte[]> GenerateGroupPdfAsync(GroupPdfCover cover, IReadOnlyList<AuditReportViewModel> parts)
    {
        var sections = new List<ReportData>();
        foreach (var part in parts)
        {
            var d = await BuildReportDataAsync(part);
            foreach (var p in d.Photos)
                if (p.ImageBytes is not null)
                    p.ImageBytes = CoverCrop(p.ImageBytes, 4f / 3f);
            sections.Add(d);
        }

        // The cover's header/gauge read ReportData — a small one holding the combined score + logo.
        var rating = ScoreRating.Of(cover.CombinedScore ?? 0, 1);
        var coverData = new ReportData
        {
            AuditId = cover.GroupId,
            BranchName = cover.BranchName,
            VisitDate = cover.VisitDate,
            ScoreText = (cover.CombinedScore ?? 0).ToString("0.0", CultureInfo.InvariantCulture),
            ScorePercent = Math.Clamp(cover.CombinedScore ?? 0, 0, 100),
            RatingLabel = rating.Label,
            RatingColor = rating.RingColor,
            RatingTextColor = rating.TextColor,
            RatingBgColor = rating.BgColor,
            RatingBorderColor = rating.BorderColor
        };
        var logo = await _logo.GetLogoAsync(includeContent: true);
        if (logo is not null)
        {
            coverData.LogoUrl = logo.Url;
            coverData.LogoPng = logo.PngBytes;
            coverData.LogoSvg = logo.Svg;
        }

        var wm = await _logo.GetWatermarkAsync();
        var watermark = wm is null ? null
            : new PdfWatermark(wm.PngBytes is null ? null : Image.FromBinaryData(wm.PngBytes), wm.Svg);

        return Document.Create(doc =>
        {
            CoverPage(doc, cover, coverData, watermark);
            foreach (var d in sections)
                ReportPages(doc, d, watermark);
        }).GeneratePdf();
    }

    private void CoverPage(IDocumentContainer doc, GroupPdfCover cover, ReportData d, PdfWatermark? watermark)
    {
        doc.Page(page =>
        {
            SetUpPage(page, watermark);
            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(UiText.T("تقرير زيارة مجمّعة")).FontSize(Fs(1.5f)).ExtraBold().LineHeight(1.25f).FontColor(Primary);
                        c.Item().Text(UiText.T("نتيجة مجمّعة لكل قوالب الزيارة — تقارير الأجزاء في الصفحات التالية")).FontSize(Fs(0.85f)).Medium().FontColor(Muted);
                        c.Item().PaddingTop(R(0.4f), Mm).AlignStart()
                            .Background(Soft).CornerRadius(R(1), Mm).PaddingVertical(R(0.15f), Mm).PaddingHorizontal(R(0.75f), Mm)
                            .Text(UiText.T("زيارة مجمّعة رقم") + " " + Ltr("#" + cover.GroupId)).FontSize(Fs(0.8f)).Bold().FontColor(Primary);
                    });
                    row.ConstantItem(R(1), Mm);
                    var logoSize = d.LogoPng is not null || d.LogoSvg is not null ? R(LogoWithImageRem) : R(3.2f);
                    row.ConstantItem(logoSize, Mm).AlignTop().Height(logoSize, Mm).Element(c => Logo(c, d));
                });

                col.Item().PreventPageBreak().PaddingTop(R(1), Mm).Row(row =>
                {
                    row.Spacing(R(1), Mm);
                    if (cover.CombinedScore.HasValue)
                        row.ConstantItem(R(17), Mm).Element(c => Gauge(c, d));
                    else
                        row.ConstantItem(R(17), Mm).Element(c => CardBox(c).PaddingVertical(R(1.25f), Mm).PaddingHorizontal(R(1.25f), Mm)
                            .AlignMiddle().Column(x =>
                            {
                                x.Item().AlignCenter().Text(UiText.T("النتيجة الإجمالية")).FontSize(Fs(0.9f)).Bold().FontColor(Muted);
                                x.Item().PaddingTop(R(0.75f), Mm).AlignCenter().Text(UiText.T("غير محتسبة")).FontSize(Fs(1.2f)).ExtraBold().FontColor(Muted);
                            }));
                    row.RelativeItem().Element(c => CardBox(c).PaddingVertical(R(1.1f), Mm).PaddingHorizontal(R(1.25f), Mm)
                        .AlignMiddle().Column(x =>
                        {
                            x.Spacing(R(0.85f), Mm);
                            MetaRow(x, (UiText.T("تاريخ الزيارة"), Ltr(cover.VisitDate), false), (UiText.T("الفرع"), cover.BranchName, false));
                            MetaRow(x,
                                (UiText.T("الأجزاء المكتملة"), Ltr($"{cover.CompletedParts} / {cover.Parts.Count}"), false),
                                (UiText.T("الإقفال"), cover.ClosedText ?? "—", true));
                        }));
                });

                if (cover.IsPartial)
                {
                    col.Item().PaddingTop(R(1), Mm).Background(NoteBg).Border(Px, Mm).BorderColor(NoteBorder).CornerRadius(R(0.85f), Mm)
                        .PaddingVertical(R(0.5f), Mm).PaddingHorizontal(R(1), Mm)
                        .Text(UiText.T("نتيجة جزئية: الزيارة اتقفلت بالأجزاء المكتملة بس — الأجزاء اللي ما اتنفذتش مش داخلة في النتيجة."))
                        .FontSize(Fs(0.85f)).Bold().LineHeight(1.35f).FontColor(NoteInk);
                }

                col.Item().PaddingTop(R(1), Mm).Element(c => TableCard(c).Table(table =>
                {
                    table.ColumnsDefinition(cd =>
                    {
                        cd.RelativeColumn(3);
                        cd.RelativeColumn(2);
                        cd.RelativeColumn(2);
                        cd.ConstantColumn(R(5.5f), Mm);
                    });
                    table.Header(h =>
                    {
                        h.Cell().ColumnSpan(4).Element(e => TableTitle(e, UiText.T("نتائج القوالب")));
                        h.Cell().Element(Th).Text(UiText.T("القالب"));
                        h.Cell().Element(Th).Text(UiText.T("المفتش"));
                        h.Cell().Element(Th).Text(UiText.T("الحالة"));
                        h.Cell().Element(Th).AlignCenter().Text(UiText.T("النتيجة"));
                    });
                    for (var i = 0; i < cover.Parts.Count; i++)
                    {
                        var p = cover.Parts[i];
                        var last = i == cover.Parts.Count - 1;
                        table.Cell().Element(e => Td(e, last)).Column(x =>
                        {
                            x.Item().Text(p.TemplateName).Bold();
                            if (!p.IncludeInScoring)
                                x.Item().Text(UiText.T("غير محتسب في النتيجة المجمّعة")).FontSize(Fs(0.7f)).FontColor(Muted);
                        });
                        table.Cell().Element(e => Td(e, last)).Text(p.SupervisorName);
                        table.Cell().Element(e => Td(e, last)).Text(p.StatusLabel);
                        table.Cell().Element(e => Td(e, last)).AlignCenter().Text(p.Score.HasValue
                            ? Ltr(p.Score.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%")
                            : "—").Bold();
                    }
                }));

                col.Item().PaddingTop(R(1), Mm)
                    .Text(UiText.T("النتيجة المجمّعة = نفس معادلة التدقيق على كل إجابات الأجزاء المحتسبة مع بعض (أوزان الأسئلة مجمّعة) — مش متوسط نتائج القوالب. أسئلة العدّاد بيتطرح خصمها."))
                    .FontSize(Fs(0.75f)).FontColor(Muted);
            });

            page.Footer().Column(fc =>
            {
                fc.Item().PaddingBottom(2.5f, Mm).BorderTop(0.25f, Mm).BorderColor(Line);
                fc.Item().Row(row =>
                {
                    row.RelativeItem().Text(UiText.T("سري — للاستخدام الداخلي")).FontSize(8).FontColor(Muted);
                    row.RelativeItem().AlignCenter().Text(UiText.T("زيارة مجمّعة رقم {0} · {1}", Ltr(cover.GroupId.ToString(CultureInfo.InvariantCulture)), cover.BranchName)).FontSize(8).FontColor(Muted);
                    row.RelativeItem().AlignEnd().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                        t.Span(UiText.T("صفحة") + " ");
                        t.Span("⁦");
                        t.CurrentPageNumber();
                        t.Span(" " + UiText.T("من") + " ");
                        t.TotalPages();
                        t.Span("⁩");
                    });
                });
            });
        });
    }
}
