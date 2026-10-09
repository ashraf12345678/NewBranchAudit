using System.Globalization;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Image = QuestPDF.Infrastructure.Image;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-03: «تحميل التقرير» — the assessment result report («ملخص تنفيذي — نتيجة تقييم», mockup
/// docs/design/assessments/print/print-B-executive.png) as a server-side QuestPDF download: one A4 page,
/// 12mm margins, right-to-left (left-to-right in the English UI, same as AuditPdfService/PdfDirection),
/// Cairo from Fonts/report (AuditPdfFonts). Replaced the same day's HTML print view
/// (Views/AssessmentResults/Report + _PrintLayout + print-report.css, deleted).
///
/// Data: AssessmentReportBuilder (shared with nothing else now, but the single home of every calculation).
/// Drawing notes (CLAUDE.md rule 8):
/// - QuestPDF's Svg() can't draw text, so the ring, bars and icons are text-free SVGs generated here, with
///   numbers as Text layered on top (Layers), exactly like the audit PDF's gauge.
/// - Latin/number runs inside Arabic ("17/20", "79.5", ASM-2026-0137) are wrapped in LRI…PDI isolates (Ltr).
/// - No AutoItem() for variable text; chips use Inlined().
/// - Whole content is ScaleToFit(), so an exam with many sections shrinks instead of spilling onto page 2.
/// - Watermark on page.Background(): the image is pre-faded to 7% by CompanyLogoService.GetFadedImageAsync
///   (white knock-out + trim, the audit watermark's pipeline); the text is a very light solid colour
///   rotated −30° around its centre. Cards have no fill, so the watermark shows through them.
/// </summary>
public interface IAssessmentReportPdfService
{
    /// <summary>Null when the attempt doesn't exist or isn't fully graded yet.</summary>
    Task<byte[]?> GenerateAsync(int attemptId, string? currentUserId = null, CancellationToken ct = default);

    /// <summary>Same as <see cref="GenerateAsync"/> plus the model (for the file name / the pending check).</summary>
    Task<(AssessmentReportViewModel? Model, byte[]? Pdf)> BuildAsync(int attemptId, string? currentUserId, CancellationToken ct = default);
}

public class AssessmentReportPdfService : IAssessmentReportPdfService
{
    // ── tokens (same palette as the v1 print CSS / the mockup) ──
    private const string Ink = "#0F2A24";
    private const string Text = "#334155";
    private const string Muted = "#64748B";
    private const string Faint = "#94A3B8";
    private const string Line = "#E2E8F0";
    private const string Track = "#EEF2F6";
    private const string Gold = "#C8962A";
    private const string HeroBg = "#0E302A";
    private const string HeroSub = "#B9CBC6";
    private const string ChipBg = "#1D4039";
    private const string ChipBorder = "#2C4F48";
    private const string RingTrack = "#2A4A44";
    private const string WatermarkInk = "#EEF1F0"; // ≈ Ink at 7% on white

    private const string Font = AuditPdfFonts.Family;
    private static readonly Unit Mm = Unit.Millimetre;
    private const float WatermarkOpacity = 0.07f;

    private readonly IAssessmentReportBuilder _builder;
    private readonly ICompanyLogoService _company;
    private readonly ILogger<AssessmentReportPdfService> _logger;

    // AuditPdfFonts' constructor registers Cairo once per process — depending on it guarantees that.
    public AssessmentReportPdfService(AuditPdfFonts fonts, IAssessmentReportBuilder builder, ICompanyLogoService company,
        ILogger<AssessmentReportPdfService> logger)
    {
        _ = fonts;
        _builder = builder;
        _company = company;
        _logger = logger;
    }

    public async Task<byte[]?> GenerateAsync(int attemptId, string? currentUserId = null, CancellationToken ct = default) =>
        (await BuildAsync(attemptId, currentUserId, ct)).Pdf;

    public async Task<(AssessmentReportViewModel? Model, byte[]? Pdf)> BuildAsync(int attemptId, string? currentUserId, CancellationToken ct = default)
    {
        var vm = await _builder.BuildAsync(attemptId, currentUserId, ct);
        if (vm is null || vm.IsPending)
            return (vm, null);

        var logo = ToPdfImage(await _company.ReadImageAsync(vm.CompanyLogoUrl, ct));
        var watermark = vm.WatermarkImageUrl is null ? null
            : ToPdfImage(await _company.GetFadedImageAsync(vm.WatermarkImageUrl, WatermarkOpacity, ct));

        var pdf = Document.Create(doc => doc.Page(page => Page(page, vm, logo, watermark))).GeneratePdf();
        return (vm, pdf);
    }

    private sealed record PdfImage(Image? Raster, string? Svg);

    private PdfImage? ToPdfImage(CompanyLogo? source)
    {
        if (source is null) return null;
        if (source.Svg is not null) return new PdfImage(null, source.Svg);
        if (source.PngBytes is null) return null;
        try { return new PdfImage(Image.FromBinaryData(source.PngBytes), null); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Image {Url} could not be decoded; the report is generated without it", source.Url);
            return null;
        }
    }

    private static void DrawImage(IContainer c, PdfImage img)
    {
        if (img.Svg is not null) c.Svg(img.Svg).FitArea();
        else c.Image(img.Raster!).FitArea();
    }

    // ── page ────────────────────────────────────────────────────────────────────────────────

    private static void Page(PageDescriptor page, AssessmentReportViewModel vm, PdfImage? logo, PdfImage? watermark)
    {
        page.Size(PageSizes.A4);
        page.Margin(12, Mm);
        page.PageColor(Colors.White);
        if (PdfDirection.IsLtr) page.ContentFromLeftToRight(); else page.ContentFromRightToLeft();
        page.DefaultTextStyle(t => t.FontFamily(Font).FontSize(8.6f).LineHeight(1.35f).FontColor(Text));

        page.Background().Element(c => Watermark(c, vm, watermark));

        page.Content().ScaleToFit().Column(col =>
        {
            col.Spacing(4.2f, Mm);
            col.Item().Element(c => Header(c, vm, logo));
            col.Item().Element(c => Hero(c, vm));
            col.Item().Row(row =>
            {
                row.Spacing(4, Mm);
                row.RelativeItem(1.08f).Element(c => SectionsCard(c, vm));
                row.RelativeItem(1f).Column(stack =>
                {
                    stack.Spacing(4, Mm);
                    stack.Item().Element(c => ListCard(c, Icons.Trophy, ToneColor(AssessmentBandTone.Success), UiText.T("نقاط القوة"), vm.Strengths));
                    stack.Item().Element(c => ListCard(c, Icons.TriangleAlert, ToneColor(AssessmentBandTone.Warning), UiText.T("نقاط تحتاج تطوير"), vm.Weaknesses));
                });
            });
            if (vm.RedLines.Count > 0)
                col.Item().Element(c => RedLineAlert(c, vm));
            if (vm.Bands.Count > 0)
                col.Item().Element(c => BandsCard(c, vm));
            col.Item().Element(c => Recommendation(c, vm));
            col.Item().PaddingTop(4, Mm).Element(c => Signatures(c, vm));
        });

        page.Footer().Element(c => Footer(c, vm));
    }

    // ── watermark (page background, whole physical page) ────────────────────────────────────

    private static void Watermark(IContainer container, AssessmentReportViewModel vm, PdfImage? image)
    {
        if (image is null && vm.WatermarkText is null) return;
        container.AlignCenter().AlignMiddle().Column(col =>
        {
            if (image is not null)
                col.Item().AlignCenter().Width(116, Mm).Height(80, Mm).Element(c => DrawImage(c, image));
            if (vm.WatermarkText is not null)
            {
                // rotate −30° around the box centre: translate to centre, rotate, translate back
                const float w = 150, h = 22;
                col.Item().PaddingTop(4, Mm).AlignCenter().Width(w, Mm).Height(h, Mm)
                    .OffsetX(w / 2, Mm).OffsetY(h / 2, Mm).Rotate(-30).OffsetX(-w / 2, Mm).OffsetY(-h / 2, Mm)
                    .AlignCenter().AlignMiddle()
                    .Text(vm.WatermarkText).FontSize(26).ExtraBold().FontColor(WatermarkInk);
            }
        });
    }

    // ── header: app (start) · company (end) ─────────────────────────────────────────────────

    private static void Header(IContainer container, AssessmentReportViewModel vm, PdfImage? logo)
    {
        container.Row(row =>
        {
            row.RelativeItem().AlignMiddle().Row(app =>
            {
                app.Spacing(3, Mm);
                app.ConstantItem(12, Mm).Height(12, Mm).Background("#0F8F72").CornerRadius(3, Mm)
                    .Padding(1.6f, Mm).Svg(Icons.RaqibSymbol).FitArea();
                app.RelativeItem().AlignMiddle().Column(c =>
                {
                    c.Item().Text("رقيب").FontSize(15).ExtraBold().LineHeight(1.1f).FontColor(Ink);
                    c.Item().Text(UiText.T("منصة الجودة والتدقيق")).FontSize(7.6f).FontColor(Muted);
                });
            });

            row.RelativeItem().AlignMiddle().PdfAlignEnd().Row(company =>
            {
                company.Spacing(3, Mm);
                if (logo is not null)
                    company.ConstantItem(13, Mm).Height(13, Mm).Element(c => DrawImage(c, logo));
                company.ConstantItem(62, Mm).AlignMiddle().Column(c =>
                {
                    if (vm.CompanyName is not null)
                        c.Item().Text(vm.CompanyName).FontSize(10.5f).ExtraBold().FontColor(Ink);
                    c.Item().Text(UiText.T("ملخص تنفيذي — نتيجة تقييم")).FontSize(8.6f).Bold().FontColor(Ink);
                    c.Item().Text(UiText.T("إدارة الجودة والتدريب")).FontSize(7.6f).FontColor(Muted);
                });
            });
        });
    }

    // ── dark hero ───────────────────────────────────────────────────────────────────────────

    private static void Hero(IContainer container, AssessmentReportViewModel vm)
    {
        container.Background(HeroBg).CornerRadius(5, Mm).PaddingVertical(6, Mm).PaddingHorizontal(7, Mm).Row(row =>
        {
            row.Spacing(7, Mm);

            const float ring = 30;
            row.ConstantItem(ring, Mm).Height(ring, Mm).AlignMiddle().Layers(l =>
            {
                var size = $"width=\"{ring.ToString(CultureInfo.InvariantCulture)}mm\" height=\"{ring.ToString(CultureInfo.InvariantCulture)}mm\"";
                l.PrimaryLayer().Svg(ScoreRing.Svg(vm.ScorePercent, OnDarkColor(vm.BandTone), size, RingTrack)).FitArea();
                l.Layer().AlignCenter().AlignMiddle().Text(Ltr(P(vm.ScorePercent))).FontSize(17).ExtraBold().LineHeight(1).FontColor(Colors.White);
            });

            row.RelativeItem().AlignMiddle().Column(c =>
            {
                c.Spacing(1.6f, Mm);
                c.Item().Text(vm.TakerName).FontSize(18).ExtraBold().LineHeight(1.25f).FontColor(Colors.White);
                var sub = vm.BranchName is null ? vm.ExamName : $"{UiText.T("مدير فرع {0}", vm.BranchName)} · {vm.ExamName}";
                c.Item().Text(sub).FontSize(8.6f).FontColor(HeroSub);
                c.Item().PaddingTop(1, Mm).Inlined(chips =>
                {
                    chips.Spacing(2, Mm);
                    foreach (var chip in new[]
                    {
                        vm.SubmittedAtLocal.ToString("d MMMM yyyy", QmDashboardFormat.DisplayCulture),
                        UiText.T("المحاولة {0} من {1}", vm.AttemptNumber, vm.MaxAttempts),
                        UiText.T("النجاح {0}", vm.PassingPercent)
                    })
                    {
                        chips.Item().Background(ChipBg).Border(0.25f, Mm).BorderColor(ChipBorder).CornerRadius(3, Mm)
                            .PaddingVertical(0.7f, Mm).PaddingHorizontal(3.4f, Mm)
                            .Text(chip).FontSize(8).SemiBold().FontColor("#E6EEEC");
                    }
                });
            });

            row.ConstantItem(40, Mm).AlignMiddle().Background(Colors.White).CornerRadius(3.5f, Mm)
                .PaddingVertical(3.5f, Mm).PaddingHorizontal(3, Mm).Column(c =>
                {
                    c.Spacing(0.6f, Mm);
                    c.Item().AlignCenter().Text(UiText.T("المستوى")).FontSize(7.6f).FontColor(Muted);
                    var label = vm.BandLabel ?? (vm.Passed ? UiText.T("ناجح") : UiText.T("راسب"));
                    c.Item().AlignCenter().Text(label).FontSize(15).ExtraBold().LineHeight(1.3f).FontColor(ToneColor(vm.BandTone));
                    var note = vm.BandRequiresRetake ? UiText.T("يحتاج تدريب وإعادة اختبار") : vm.BandDescription;
                    if (!string.IsNullOrWhiteSpace(note))
                        c.Item().AlignCenter().Text(note).FontSize(7.4f).FontColor(Muted).AlignCenter();
                });
        });
    }

    // ── cards ───────────────────────────────────────────────────────────────────────────────

    private static IContainer Card(IContainer c) =>
        c.Border(0.3f, Mm).BorderColor(Line).CornerRadius(4, Mm).PaddingVertical(4.2f, Mm).PaddingHorizontal(5, Mm);

    private static void CardTitle(IContainer c, string iconSvg, string title) =>
        c.PaddingBottom(3, Mm).Row(row =>
        {
            row.Spacing(2, Mm);
            row.ConstantItem(4.6f, Mm).Height(4.6f, Mm).AlignMiddle().Svg(iconSvg).FitArea();
            row.RelativeItem().AlignMiddle().Text(title).FontSize(10.5f).ExtraBold().FontColor(Ink);
        });

    private static void SectionsCard(IContainer container, AssessmentReportViewModel vm)
    {
        Card(container).Column(col =>
        {
            col.Item().Element(c => CardTitle(c, Icons.Layers(Ink), UiText.T("الأداء حسب المحور")));
            col.Item().Column(rows =>
            {
                rows.Spacing(3.2f, Mm);
                foreach (var s in vm.Sections)
                {
                    var tone = ToneColor(s.Tone);
                    rows.Item().Row(row =>
                    {
                        row.Spacing(3, Mm);
                        row.RelativeItem().AlignMiddle().Column(name =>
                        {
                            name.Item().Text(s.Name).FontSize(8.6f).Bold().LineHeight(1.4f).FontColor(Ink);
                            if (s.RedLineFailed)
                                name.Item().Text(UiText.T("خط أحمر")).FontSize(7).Bold().FontColor(ToneColor(AssessmentBandTone.Danger));
                        });
                        row.ConstantItem(30, Mm).Height(5, Mm).AlignMiddle().Svg(BarSvg(s.Percent, vm.PassingPercent, tone)).FitArea();
                        row.ConstantItem(14, Mm).AlignMiddle().PdfAlignEnd().Text(t =>
                        {
                            t.Span("⁦" + P(s.Score)).FontSize(10).ExtraBold().FontColor(tone);
                            t.Span("/" + P(s.MaxPoints) + "⁩").FontSize(7).SemiBold().FontColor(Faint);
                        });
                    });
                }
            });
            col.Item().PaddingTop(3.6f, Mm).Row(row =>
            {
                row.Spacing(1.6f, Mm);
                row.ConstantItem(0.6f, Mm).Height(3, Mm).AlignMiddle().Background(Gold);
                row.RelativeItem().AlignMiddle().Text(UiText.T("خط حد النجاح {0}%", vm.PassingPercent)).FontSize(7.4f).FontColor(Muted);
            });
        });
    }

    private static void ListCard(IContainer container, Func<string, string> icon, string iconColor, string title, List<ReportSectionRow> items)
    {
        Card(container).Column(col =>
        {
            col.Item().Element(c => CardTitle(c, icon(iconColor), title));
            if (items.Count == 0)
            {
                col.Item().Text(UiText.T("لا يوجد")).FontColor(Faint);
                return;
            }
            col.Item().Column(list =>
            {
                list.Spacing(1.6f, Mm);
                foreach (var s in items)
                    list.Item().Row(row =>
                    {
                        row.ConstantItem(3.5f, Mm).Text("•").FontColor(Ink);
                        row.RelativeItem().Text($"{s.Name} ({P(s.Percent)}%)");
                    });
            });
        });
    }

    private static void RedLineAlert(IContainer container, AssessmentReportViewModel vm)
    {
        var danger = ToneColor(AssessmentBandTone.Danger);
        container.Background("#FEF2F2").Border(0.3f, Mm).BorderColor("#FCA5A5").CornerRadius(4, Mm)
            .PaddingVertical(3.4f, Mm).PaddingHorizontal(5, Mm).Row(row =>
            {
                row.Spacing(2.5f, Mm);
                row.ConstantItem(4.6f, Mm).Height(4.6f, Mm).Svg(Icons.Siren(danger)).FitArea();
                row.RelativeItem().Column(c =>
                {
                    foreach (var r in vm.RedLines)
                        c.Item().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontColor("#7F1D1D"));
                            t.Span(UiText.T("إخفاق في سؤال «خط أحمر»")).Bold().FontColor("#991B1B");
                            t.Span(" — " + Ltr(r.Reference) + " " + r.Title + (r.Label is not null ? $" ({r.Label})" : null));
                        });
                    c.Item().Text(UiText.T("سياسة الشركة: الخطأ في سلامة الغذاء = عدم اجتياز المحور، ويستوجب تدريبًا فوريًا مهما كانت الدرجة الكلية") + ".")
                        .FontColor("#7F1D1D");
                });
            });
    }

    private static void BandsCard(IContainer container, AssessmentReportViewModel vm)
    {
        Card(container).Column(col =>
        {
            col.Item().Element(c => CardTitle(c, Icons.Award(Ink), UiText.T("مستوى التقييم حسب السياسة")));
            col.Item().Row(row =>
            {
                row.Spacing(3, Mm);
                foreach (var b in vm.Bands)
                {
                    var tone = ToneColor(b.Tone);
                    var box = row.RelativeItem();
                    box = b.IsMine
                        ? box.Background(SoftColor(b.Tone)).Border(0.6f, Mm).BorderColor(tone)
                        : box.Border(0.3f, Mm).BorderColor(Line);
                    box.CornerRadius(3, Mm).PaddingVertical(2.6f, Mm).PaddingHorizontal(2, Mm).Column(c =>
                    {
                        c.Spacing(0.6f, Mm);
                        var range = b.MinPercent == 0 ? UiText.T("أقل من {0}", b.MaxPercent + 1) : $"{b.MinPercent} – {b.MaxPercent}";
                        c.Item().AlignCenter().Text(range).FontSize(9.6f).ExtraBold().FontColor(tone);
                        c.Item().AlignCenter().Text(b.IsMine ? UiText.T("{0} ← المستوى الحالي", b.Label) : b.Label).FontSize(8).AlignCenter();
                    });
                }
            });
        });
    }

    private static void Recommendation(IContainer container, AssessmentReportViewModel vm)
    {
        container.Background("#F0FDF4").Border(0.3f, Mm).BorderColor("#86EFAC").CornerRadius(4, Mm)
            .PaddingVertical(3.6f, Mm).PaddingHorizontal(5, Mm).Column(c =>
            {
                c.Item().Text(t =>
                {
                    t.DefaultTextStyle(s => s.LineHeight(1.6f).FontColor(Ink));
                    t.Span(UiText.T("التوصية:")).Bold().FontColor("#065F46");
                    t.Span(" " + vm.Recommendation);
                });
                if (vm.RetakeAvailableAtLocal is DateTime at)
                    c.Item().Text(UiText.T("إعادة الاختبار متاحة بعد {0}", at.ToString("d MMMM yyyy h:mm tt", QmDashboardFormat.DisplayCulture)))
                        .FontColor(Muted);
            });
    }

    private static void Signatures(IContainer container, AssessmentReportViewModel vm)
    {
        container.ShowEntire().Row(row =>
        {
            row.ConstantItem(58, Mm).Element(c => SignLine(c, UiText.T("مسئول التدريب — {0}", vm.SignerName)));
            row.RelativeItem();
            row.ConstantItem(58, Mm).Element(c => SignLine(c, UiText.T("اطلع عليه: مدير العمليات")));
        });
    }

    private static void SignLine(IContainer c, string text) =>
        c.BorderTop(0.3f, Mm).BorderColor(Faint).PaddingTop(2, Mm).AlignCenter().Text(text).FontSize(8).FontColor(Muted).AlignCenter();

    private static void Footer(IContainer container, AssessmentReportViewModel vm)
    {
        container.PaddingTop(2, Mm).BorderTop(0.3f, Mm).BorderColor(Line).PaddingTop(2.4f, Mm).Row(row =>
        {
            row.Spacing(4, Mm);
            row.RelativeItem().Text(UiText.T("سري — للاستخدام الداخلي · إدارة الجودة والتدريب")).FontSize(7).FontColor(Faint);
            row.RelativeItem(1.6f).AlignCenter().Text(
                    UiText.T("تم الإصدار من رقيب · {0}", vm.IssuedAtLocal.ToString("d MMMM yyyy · h:mm tt", QmDashboardFormat.DisplayCulture))
                    + " · " + Ltr(vm.ReferenceNumber))
                .FontSize(7).FontColor(Faint).AlignCenter();
            row.RelativeItem().PdfAlignEnd().Text(UiText.T("صفحة {0} / {1}", 1, 1)).FontSize(7).FontColor(Faint);
        });
    }

    // ── SVG pieces (text-free) ──────────────────────────────────────────────────────────────

    /// <summary>Track + fill from the reading start (right in Arabic) + the gold pass-mark tick. 300×50 user
    /// units = the 30×5mm slot.</summary>
    private static string BarSvg(decimal percent, int passPercent, string color)
    {
        const double w = 300, trackY = 14, trackH = 22;
        var inv = CultureInfo.InvariantCulture;
        string F(double v) => v.ToString("0.##", inv);
        var fill = w * (double)Math.Clamp(percent, 0, 100) / 100;
        var pass = w * Math.Clamp(passPercent, 0, 100) / 100.0;
        var rtl = !PdfDirection.IsLtr;
        var fillX = rtl ? w - fill : 0;
        var markX = (rtl ? w - pass : pass) - 3;
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(w)} 50\">" +
               $"<rect x=\"0\" y=\"{F(trackY)}\" width=\"{F(w)}\" height=\"{F(trackH)}\" rx=\"{F(trackH / 2)}\" fill=\"{Track}\"/>" +
               (fill > 0 ? $"<rect x=\"{F(fillX)}\" y=\"{F(trackY)}\" width=\"{F(fill)}\" height=\"{F(trackH)}\" rx=\"{F(trackH / 2)}\" fill=\"{color}\"/>" : "") +
               $"<rect x=\"{F(Math.Clamp(markX, 0, w - 6))}\" y=\"0\" width=\"6\" height=\"50\" rx=\"2\" fill=\"{Gold}\"/>" +
               "</svg>";
    }

    /// <summary>Lucide icons (ISC licence) as stroke-only SVG, colour baked in.</summary>
    private static class Icons
    {
        private static string Wrap(string color, string body) =>
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"{color}\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{body}</svg>";

        public static string Layers(string c) => Wrap(c,
            "<path d=\"m12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83Z\"/>" +
            "<path d=\"m22 17.65-9.17 4.16a2 2 0 0 1-1.66 0L2 17.65\"/><path d=\"m22 12.65-9.17 4.16a2 2 0 0 1-1.66 0L2 12.65\"/>");

        public static string Trophy(string c) => Wrap(c,
            "<path d=\"M6 9H4.5a2.5 2.5 0 0 1 0-5H6\"/><path d=\"M18 9h1.5a2.5 2.5 0 0 0 0-5H18\"/><path d=\"M4 22h16\"/>" +
            "<path d=\"M10 14.66V17c0 .55-.47.98-.97 1.21C7.85 18.75 7 20.24 7 22\"/><path d=\"M14 14.66V17c0 .55.47.98.97 1.21C16.15 18.75 17 20.24 17 22\"/>" +
            "<path d=\"M18 2H6v7a6 6 0 0 0 12 0V2Z\"/>");

        public static string TriangleAlert(string c) => Wrap(c,
            "<path d=\"m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3\"/><path d=\"M12 9v4\"/><path d=\"M12 17h.01\"/>");

        public static string Siren(string c) => Wrap(c,
            "<path d=\"M7 18v-6a5 5 0 1 1 10 0v6\"/><path d=\"M5 21a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-1a2 2 0 0 0-2-2H7a2 2 0 0 0-2 2z\"/>" +
            "<path d=\"M21 12h1\"/><path d=\"M18.5 4.5 18 5\"/><path d=\"M2 12h1\"/><path d=\"M12 2v1\"/><path d=\"m4.929 4.929.707.707\"/><path d=\"M12 12v6\"/>");

        public static string Award(string c) => Wrap(c,
            "<path d=\"m15.477 12.89 1.515 8.526a.5.5 0 0 1-.81.47l-3.58-2.687a1 1 0 0 0-1.197 0l-3.586 2.686a.5.5 0 0 1-.81-.469l1.514-8.526\"/>" +
            "<circle cx=\"12\" cy=\"8\" r=\"6\"/>");

        /// <summary>wwwroot/img/brand/raqib-symbol.svg with its CSS var()/currentColor resolved (Skia's SVG
        /// renderer supports neither): gold wisps, white eye, teal pupil, white check.</summary>
        public const string RaqibSymbol =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"8 0 80 64\"><defs>" +
            "<linearGradient id=\"w\" x1=\"0\" y1=\"1\" x2=\"0\" y2=\"0\"><stop offset=\"0\" stop-color=\"#c8962a\"/><stop offset=\"1\" stop-color=\"#e0b04a\"/></linearGradient>" +
            "<linearGradient id=\"p\" x1=\"0\" y1=\"0\" x2=\"1\" y2=\"1\"><stop offset=\"0\" stop-color=\"#2fd3b3\"/><stop offset=\"1\" stop-color=\"#0b6b5a\"/></linearGradient></defs>" +
            "<g fill=\"none\" stroke=\"url(#w)\" stroke-width=\"2.6\" stroke-linecap=\"round\"><path d=\"M13.7 54C11 42 20 32 27 25C31 21 33 15 31.5 10\"/>" +
            "<path d=\"M22.5 60C20 48 30 36 37 29C41 25 41.5 18 40 12\"/><path d=\"M40.6 20.2L44.2 17.4\"/></g>" +
            "<circle cx=\"33.2\" cy=\"5.4\" r=\"2\" fill=\"#e0b04a\"/>" +
            "<path d=\"M28 44C36 34 46 30.5 56 30.5S76 34 84 44C76 54 66 57.5 56 57.5S36 54 28 44Z\" fill=\"none\" stroke=\"#ffffff\" stroke-width=\"3.6\" stroke-linejoin=\"round\"/>" +
            "<circle cx=\"56\" cy=\"44\" r=\"9.4\" fill=\"url(#p)\"/>" +
            "<path d=\"M51.7 44.4l3.1 3.1 5.7-6.1\" fill=\"none\" stroke=\"#fff\" stroke-width=\"2.6\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>";
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────────────

    private static string ToneColor(AssessmentBandTone tone) => tone switch
    {
        AssessmentBandTone.Info => "#0284C7",
        AssessmentBandTone.Warning => "#D97706",
        AssessmentBandTone.Danger => "#DC2626",
        _ => "#059669"
    };

    private static string SoftColor(AssessmentBandTone tone) => tone switch
    {
        AssessmentBandTone.Info => "#F0F9FF",
        AssessmentBandTone.Warning => "#FFFBEB",
        AssessmentBandTone.Danger => "#FEF2F2",
        _ => "#ECFDF5"
    };

    /// <summary>The ring on the dark hero needs the lighter shade.</summary>
    private static string OnDarkColor(AssessmentBandTone tone) => tone switch
    {
        AssessmentBandTone.Info => "#38BDF8",
        AssessmentBandTone.Warning => "#FBBF24",
        AssessmentBandTone.Danger => "#F87171",
        _ => "#34D399"
    };

    private static string P(decimal v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>LRI … PDI: keeps "17/20", "79.5" and "ASM-2026-0137" left-to-right inside Arabic text.</summary>
    private static string Ltr(string s) => "⁦" + s + "⁩";
}

internal static class AssessmentPdfAlign
{
    /// <summary>Reading-end alignment (left in Arabic) — PdfDirection.AlignEnd under a name that doesn't
    /// clash with QuestPDF's own extension methods.</summary>
    public static IContainer PdfAlignEnd(this IContainer c) => PdfDirection.AlignEnd(c);
}
