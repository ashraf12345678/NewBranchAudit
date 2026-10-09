using System.Globalization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using QuestPDF.Drawing;
using QuestPDF.Elements;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SixLabors.ImageSharp.Processing;
using Image = QuestPDF.Infrastructure.Image;
using SharpImage = SixLabors.ImageSharp.Image;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Audit report → PDF, drawn in-process with QuestPDF from the client's "Design B — emerald"
/// HTML template (report_B — طلب المستخدم "do option two for this template"). Built from the
/// same AuditReportViewModel the on-screen report uses, so the two can't drift.
///
/// History: 2026-09-19 first attempt = QuestPDF drawing an app-defined layout (not a client
/// design). 2026-09-21 = replaced with headless Chromium printing an HTML copy of "Design A —
/// navy"; abandoned 2026-09-22 because the shared host wouldn't let a browser process start
/// (Puppeteer timed out connecting to Chromium's DevTools endpoint). Back to QuestPDF now, which
/// needs nothing but the .NET process itself, so it works on any host that can run this app at
/// all — this time drawing "Design B" faithfully.
///
/// 2026-09-29: the layout now mirrors the live report page (Views/Audits/_AuditReportDesignB +
/// wwwroot/css/audit-report-design-b.css) section by section, in the same order, as ONE flowing
/// page sequence: header → hero (gauge + info) → KPIs → severity/category panels →
/// failed-items table → tickets table → evidence photos → policy note → signatures (last).
/// Sizes are the CSS values converted with one fixed scale (see <see cref="R"/>/<see cref="Fs"/>),
/// so proportions match the web card for card. Pagination rules: a card never splits
/// (PreventPageBreak — it fits or moves whole), a section title never ends a page without its
/// first row (titles live in the table header / in the first photo row's keep-together block),
/// tables continue row by row with their header repeated, the running header is on every page
/// after the first, and the signature block is always whole (ShowEntire).
///
/// Font: Cairo (SIL OFL, see Fonts/report/OFL.txt), extracted from the template's own embedded
/// @font-face data and converted woff2→ttf — see AuditPdfFonts.
///
/// Fidelity notes vs. the HTML template: QuestPDF's Svg() element does not use the app's
/// registered font for text drawn *inside* the SVG (confirmed by direct test — falls back to a
/// generic font, renders as tofu boxes for anything embedded that way), so every numeral shown
/// inside a ring/donut (score %, counts) is a separate Text element layered on top of a
/// text-free SVG via Layers() — same visual result, different composition than the CSS original.
/// </summary>
public partial class AuditPdfService
{
    // ── Design B tokens (= audit-report-design-b.css :root — keep in sync, CLAUDE.md rule 8) ──
    private const string Primary = "#064E3B";
    private const string Accent = "#10B981";
    private const string Bg = "#F3F8F5";
    private const string Card = "#FFFFFF";
    private const string Ink = "#14261F";
    private const string Muted = "#4F665D";
    private const string Line = "#CFE1D8";
    private const string Soft = "#E4F0EA";
    private const string CategoryBarColor = "#059669"; // --rb-cat-bar

    private const string Bad = "#DC2626";
    private const string LowInk = "#475569"; // --rb-low
    private const string LowBg = "#EEF1F5";  // --rb-low-bg

    // .rb-note
    private const string NoteBg = "#FFF6DA";
    private const string NoteBorder = "#E9C75F";
    private const string NoteInk = "#7A4A05";
    private const string NoteIcon = "#B7791F";

    private const string Font = AuditPdfFonts.Family;
    private static readonly Unit Mm = Unit.Millimetre;

    // ── CSS → PDF scale (2026-09-29) ─────────────────────────────────────────────────────────
    // One CSS rem (16px) = 3.5mm on the A4 page, i.e. the 169mm content width is ≈ a 770px-wide
    // browser report — the web keeps every side-by-side layout at that width (hero, KPIs, two
    // panels), body text (.85rem) lands at ~8.4pt and the smallest text (.6rem) at ~6pt. Every length below is
    // written as its CSS rem value through R() (mm) or Fs() (pt), so the PDF can be compared with
    // audit-report-design-b.css line by line.
    private const float RemMm = 3.5f;
    private static float R(float rem) => rem * RemMm;
    private static float Fs(float rem) => rem * RemMm * 72f / 25.4f;
    private static readonly float Px = R(1f / 16);      // a CSS 1px border
    private const float ContentWidthMm = 210 - 26 - 15;  // A4 minus the side margins set in SetUpPage

    /// <summary>EnsureSpace's minHeight parameter is in points, unlike every sizing call in this
    /// file (which pass Unit.Millimetre explicitly) — convert so callers can keep thinking in mm.</summary>
    private static float MmToPt(float mm) => mm * 72f / 25.4f;

    // 2026-10-03: QuestPDF.Settings.License (Community) is now set once at startup in Program.cs — it used to
    // be this class's static constructor; the assessment report PDF needs it too.

    private readonly IReportImageService _imageService;
    private readonly ICompanyLogoService _logo;
    private readonly ILogger<AuditPdfService> _logger;

    // AuditPdfFonts is a singleton whose constructor registers the fonts once; depending on it
    // here (even unused beyond construction) guarantees registration happened before this runs.
    public AuditPdfService(AuditPdfFonts fonts, IReportImageService imageService, ICompanyLogoService logo, ILogger<AuditPdfService> logger)
    {
        _ = fonts;
        _imageService = imageService;
        _logo = logo;
        _logger = logger;
    }

    /// <summary>
    /// Builds the same presentation data (colors, rating word, severity/category/top-item
    /// ranking) the PDF draws from, so the live report page (Views/Audits/_AuditReportDesignB)
    /// can render the identical "Design B" look without a second, diverging computation.
    /// includeImages: false (the live page's case) skips reading thumbnail bytes into memory —
    /// ReportData.Photos still carries each photo's (already small, resized) Url, which the
    /// browser can render directly. Async since generating a not-yet-cached thumbnail is I/O
    /// (see IReportImageService).
    /// </summary>
    public async Task<ReportData> BuildReportDataAsync(AuditReportViewModel r, bool includeImages = true)
    {
        var data = await ReportData.FromAsync(r, _imageService, includeImages);

        // 2026-09-26: company logo — no logo (or a missing file) leaves all three null, and both
        // renderers then keep the "شعار الشركة" placeholder.
        var logo = await _logo.GetLogoAsync(includeContent: includeImages);
        if (logo is not null)
        {
            data.LogoUrl = logo.Url;
            data.LogoPng = logo.PngBytes;
            data.LogoSvg = logo.Svg;
        }
        return data;
    }

    /// <summary>Tiny, data-free document used only by Audits/PdfDiagnostics to check that QuestPDF
    /// (and its native Skia dependency) can actually render on this host, isolated from anything
    /// audit-specific — see that action's own doc comment for why this exists.</summary>
    public byte[] GenerateTestPdf() =>
        Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.DefaultTextStyle(t => t.FontFamily(Font).FontSize(14));
                page.Content().Padding(20).Column(col =>
                {
                    col.Item().Text("PDF diagnostics test — إذا ظهر هذا الملف فالتوليد شغال.").FontColor(Primary);
                    col.Item().Text(DateTime.UtcNow.ToString("u"));
                });
            });
        }).GeneratePdf();

    public async Task<byte[]> GeneratePdfAsync(AuditReportViewModel r)
    {
        var d = await BuildReportDataAsync(r);

        // 2026-09-29: the web card shows each photo 4:3 with object-fit: cover. QuestPDF can only
        // fit (letterbox) an image, so crop each one to 4:3 around its center first.
        foreach (var p in d.Photos)
            if (p.ImageBytes is not null)
                p.ImageBytes = CoverCrop(p.ImageBytes, 4f / 3f);

        // 2026-09-26: optional watermark, PDF only (the live page never loads it). Already faded
        // to the opacity saved on the Admin hub. One Image instance for the whole document, so
        // QuestPDF embeds the bitmap once even though it is drawn on every page.
        var wm = await _logo.GetWatermarkAsync();
        var watermark = wm is null ? null
            : new PdfWatermark(wm.PngBytes is null ? null : Image.FromBinaryData(wm.PngBytes), wm.Svg);

        return Document.Create(doc => ReportPages(doc, d, watermark)).GeneratePdf();
    }

    private sealed record PdfWatermark(Image? Png, string? Svg);

    private static List<List<PdfPhotoSlot>> Chunk(List<PdfPhotoSlot> items, int size)
    {
        var result = new List<List<PdfPhotoSlot>>();
        for (var i = 0; i < items.Count; i += size)
            result.Add(items.GetRange(i, Math.Min(size, items.Count - i)));
        return result;
    }

    // ── The report: one flowing page sequence, same order as the web page ────────────────────

    private void ReportPages(IDocumentContainer doc, ReportData d, PdfWatermark? watermark)
    {
        doc.Page(page =>
        {
            SetUpPage(page, watermark);

            // Running header on every page except the first (which has the full report header).
            page.Header().SkipOnce().Element(c => RunHeader(c, d));

            page.Content().Column(col =>
            {
                col.Item().Element(c => Header(c, d));

                // Each card is kept whole: PreventPageBreak moves it to the next page when it
                // doesn't fit in what's left of this one (2026-09-29 — the production PDF split the
                // "top items" card, leaving its last line alone on a nearly blank page 2).
                col.Item().PreventPageBreak().PaddingTop(R(1), Mm).Element(c => Hero(c, d));
                col.Item().PreventPageBreak().PaddingTop(R(1), Mm).Element(c => Kpis(c, d));
                col.Item().PreventPageBreak().PaddingTop(R(1), Mm).Element(c => Panels(c, d));

                // Tables may continue on the next page row by row (header repeated).
                col.Item().PaddingTop(R(1), Mm).Element(c => FailedTable(c, d));
                col.Item().PaddingTop(R(1), Mm).Element(c => TicketsTable(c, d));
                // Photos → note → signatures (always last, never split, never alone on a page):
                // one dynamic unit that decides per page what goes together — see ClosingSection.
                col.Item().PaddingTop(R(1), Mm).Dynamic(new ClosingSection(this, d));
            });

            Footer(page, d);
        });
    }

    // ── header (.rb-hdr) ─────────────────────────────────────────────────────────────────────

    private void Header(IContainer container, ReportData d)
    {
        container.Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                c.Item().Text(UiText.T("تقرير زيارة فرع")).FontSize(Fs(1.5f)).ExtraBold().LineHeight(1.25f).FontColor(Primary);
                c.Item().Text(UiText.T("نظام زيارات الفروع — تقييم الجودة والامتثال")).FontSize(Fs(0.85f)).Medium().FontColor(Muted);
                // inline-block pill: AlignStart shrinks it to its text instead of the full column width.
                c.Item().PaddingTop(R(0.4f), Mm).AlignStart()
                    .Background(Soft).CornerRadius(R(1), Mm).PaddingVertical(R(0.15f), Mm).PaddingHorizontal(R(0.75f), Mm)
                    .Text(UiText.T("تقرير رقم") + " " + Ltr("#" + d.AuditId)).FontSize(Fs(0.8f)).Bold().FontColor(Primary);
            });
            row.ConstantItem(R(1), Mm);
            var logo = d.LogoPng is not null || d.LogoSvg is not null ? R(LogoWithImageRem) : R(3.2f);
            row.ConstantItem(logo, Mm).AlignTop().Height(logo, Mm).Element(c => Logo(c, d));
        });
    }

    /// <summary>Diameter of the round uploaded-logo slot (.rb-logo-img, 5.5rem).</summary>
    private const float LogoWithImageRem = 5.5f;

    private static void Logo(IContainer container, ReportData d)
    {
        if (d.LogoPng is not null || d.LogoSvg is not null)
        {
            // 2026-09-26 (user feedback): a bigger, round logo that fills the whole slot — no white
            // frame/inset. The image is already clipped to a circle (CompanyLogoService), the
            // white disc only shows through transparent parts of the logo.
            var radius = R(LogoWithImageRem) / 2;
            container.Layers(l =>
            {
                l.Layer().Background(Colors.White).CornerRadius(radius, Mm);
                var art = l.PrimaryLayer();
                if (d.LogoSvg is not null)
                    art.Svg(d.LogoSvg).FitArea();
                else
                    art.Image(d.LogoPng!).FitArea();
                l.Layer().Border(2 * Px, Mm).BorderColor(Line).CornerRadius(radius, Mm);
            });
            return;
        }

        container.Background(Primary).CornerRadius(R(0.9f), Mm)
            .AlignCenter().AlignMiddle().Text(UiText.T("شعار") + "\n" + UiText.T("الشركة"))
            .FontSize(Fs(0.65f)).Bold().LineHeight(1.25f).FontColor("#A7E3CB").AlignCenter();
    }

    // ── hero (.rb-hero): gauge + info card ───────────────────────────────────────────────────

    private void Hero(IContainer container, ReportData d)
    {
        container.Row(row =>
        {
            row.Spacing(R(1), Mm);
            row.ConstantItem(R(17), Mm).Element(c => Gauge(c, d));
            row.RelativeItem().Element(c => MetaCard(c, d));
        });
    }

    private static IContainer CardBox(IContainer c, float radiusRem = 1f) =>
        c.Background(Card).Border(Px, Mm).BorderColor(Line).CornerRadius(R(radiusRem), Mm);

    private void Gauge(IContainer container, ReportData d)
    {
        CardBox(container).PaddingVertical(R(1.25f), Mm).PaddingHorizontal(R(1.25f), Mm)
            .AlignMiddle().Column(c =>
            {
                c.Item().AlignCenter().Text(UiText.T("النتيجة الإجمالية")).FontSize(Fs(0.9f)).Bold().FontColor(Muted);
                var ring = R(12.5f);
                c.Item().PaddingTop(R(0.75f), Mm).AlignCenter().Width(ring, Mm).Height(ring, Mm).Layers(l =>
                {
                    // 2026-09-26: shared ScoreRing (same geometry as the live page), tier colors.
                    l.PrimaryLayer().Svg(ScoreRing.Svg(d.ScorePercent, d.RatingColor, $"width=\"{ring.ToString(CultureInfo.InvariantCulture)}mm\" height=\"{ring.ToString(CultureInfo.InvariantCulture)}mm\"")).FitArea();
                    l.Layer().AlignCenter().AlignMiddle().Text(t =>
                    {
                        t.AlignCenter();
                        // Span, not Line: Line() appends a line break that pushes the number up.
                        // "85.5" + a smaller "%" (.rb-ring-pct small = 0.55em), inside one LTR isolate.
                        t.DefaultTextStyle(s => s.LineHeight(1).FontColor(d.RatingTextColor));
                        t.Span("⁦" + d.ScoreText).FontSize(Fs(2.35f)).ExtraBold();
                        t.Span("%⁩").FontSize(Fs(2.35f * 0.55f)).Bold();
                    });
                });
                c.Item().PaddingTop(R(0.9f), Mm).AlignCenter()
                    .Background(d.RatingBgColor).Border(Px, Mm).BorderColor(d.RatingBorderColor).CornerRadius(R(1), Mm)
                    .PaddingVertical(R(0.3f), Mm).PaddingHorizontal(R(1.25f), Mm)
                    .Text(d.RatingLabel).FontSize(Fs(1)).ExtraBold().FontColor(d.RatingTextColor);
            });
    }

    private void MetaCard(IContainer container, ReportData d)
    {
        CardBox(container).PaddingVertical(R(1.1f), Mm).PaddingHorizontal(R(1.25f), Mm)
            .AlignMiddle().Column(c =>
            {
                c.Spacing(R(0.85f), Mm);
                MetaRow(c, (UiText.T("تاريخ الزيارة"), Ltr(d.VisitDate), false), (UiText.T("الفرع"), d.BranchName, false));
                MetaRow(c, (UiText.T("المشرف"), d.SupervisorName, false), (UiText.T("مدير الفرع"), d.ManagerName ?? "—", false));
                MetaRow(c,
                    (UiText.T("البريد"), string.IsNullOrWhiteSpace(d.ManagerEmail) ? "—" : Ltr(d.ManagerEmail), true),
                    (UiText.T("الموبايل"), string.IsNullOrWhiteSpace(d.ManagerPhone) ? "—" : Ltr(d.ManagerPhone), true));
            });
    }

    private void MetaRow(ColumnDescriptor c, (string K, string V, bool Small) a, (string K, string V, bool Small) b)
    {
        c.Item().Row(row =>
        {
            row.Spacing(R(1.25f), Mm);
            foreach (var (k, v, small) in new[] { a, b })
                row.RelativeItem().Column(x =>
                {
                    x.Item().Text(k).FontSize(Fs(0.72f)).FontColor(Muted);
                    x.Item().PaddingTop(R(0.1f), Mm).Text(v).FontSize(Fs(small ? 0.8f : 0.9f)).Bold();
                });
        });
    }

    // ── KPI row (.rb-kpis) ───────────────────────────────────────────────────────────────────

    private void Kpis(IContainer container, ReportData d)
    {
        container.Row(row =>
        {
            row.Spacing(R(0.75f), Mm);
            row.RelativeItem().Element(c => Kpi(c, UiText.T("المخالفات الحرجة"), d.CriticalCount, Bad, d.CriticalCount > 0 ? Bad : Ink));
            row.RelativeItem().Element(c => Kpi(c, UiText.T("التذاكر الصادرة"), d.TicketsCount, Accent, Ink));
            row.RelativeItem().Element(c => Kpi(c, UiText.T("إجمالي البنود"), d.TotalItems, Primary, Ink));
        });
    }

    private void Kpi(IContainer container, string label, int value, string stripColor, string valueColor)
    {
        // The 4px strip is an overlay on the card's top edge (CSS ::before, absolute), clipped by
        // the card's rounded corners — it doesn't push the content down.
        CardBox(container).Layers(l =>
        {
            l.PrimaryLayer().PaddingVertical(R(1.1f), Mm).PaddingHorizontal(R(1.25f), Mm).Column(x =>
            {
                x.Item().Text(label).FontSize(Fs(0.8f)).FontColor(Muted);
                x.Item().PaddingTop(R(0.2f), Mm).Text(value.ToString(CultureInfo.InvariantCulture))
                    .FontSize(Fs(1.75f)).Bold().LineHeight(1.15f).FontColor(valueColor);
            });
            l.Layer().AlignTop().Height(4 * Px, Mm).Background(stripColor);
        });
    }

    // ── two panels (.rb-two): severity donut + category deductions ─────────────────────────

    private void Panels(IContainer container, ReportData d)
    {
        container.Row(row =>
        {
            row.Spacing(R(1), Mm);
            row.RelativeItem().Element(c => SeverityPanel(c, d));
            row.RelativeItem().Element(c => CategoryPanel(c, d));
        });
    }

    private static IContainer Panel(IContainer c) =>
        CardBox(c).PaddingVertical(R(1.1f), Mm).PaddingHorizontal(R(1.25f), Mm);

    private static void PanelTitle(IContainer c, string text) =>
        c.Text(text).FontSize(Fs(1)).ExtraBold().FontColor(Primary);

    private void SeverityPanel(IContainer container, ReportData d)
    {
        Panel(container).Column(c =>
        {
            c.Item().Element(x => PanelTitle(x, UiText.T("توزيع المخالفات حسب الخطورة")));

            if (d.FailedTotal == 0)
            {
                c.Item().PaddingVertical(R(1.5f), Mm).AlignCenter().Text(UiText.T("لا توجد بنود مخالفة في هذه الزيارة.")).FontSize(Fs(0.85f)).FontColor(Muted);
                return;
            }

            c.Item().PaddingTop(R(0.75f), Mm).Row(row =>
            {
                row.Spacing(R(1), Mm);
                var size = R(7);
                row.ConstantItem(size, Mm).Height(size, Mm).Layers(l =>
                {
                    l.PrimaryLayer().Svg(DonutSvg(d.Severity)).FitArea();
                    l.Layer().AlignCenter().AlignMiddle().Column(x =>
                    {
                        x.Item().AlignCenter().Text(d.FailedTotal.ToString(CultureInfo.InvariantCulture)).FontSize(Fs(0.95f)).ExtraBold().LineHeight(1.2f).FontColor(Primary);
                        x.Item().AlignCenter().Text(UiText.T("مخالفة")).FontSize(Fs(0.6f)).LineHeight(1.2f).FontColor(Muted);
                    });
                });
                row.RelativeItem().AlignMiddle().Column(legend =>
                {
                    foreach (var s in d.Severity)
                    {
                        legend.Item().PaddingVertical(R(0.35f), Mm).Row(lr =>
                        {
                            lr.Spacing(R(0.5f), Mm);
                            lr.ConstantItem(R(0.7f), Mm).AlignMiddle().Height(R(0.7f), Mm).Background(s.Color).CornerRadius(2 * Px, Mm);
                            lr.RelativeItem().AlignMiddle().Text(s.Label).FontSize(Fs(0.85f));
                            lr.AutoItem().AlignMiddle().Text(s.Count.ToString(CultureInfo.InvariantCulture)).FontSize(Fs(0.85f)).Bold();
                        });
                    }
                });
            });
        });
    }

    private void CategoryPanel(IContainer container, ReportData d)
    {
        Panel(container).Column(c =>
        {
            c.Item().Element(x => PanelTitle(x, UiText.T("الخصم حسب التصنيف")));

            if (d.Categories.Count == 0)
            {
                c.Item().PaddingTop(R(0.5f), Mm).Text(UiText.T("لا توجد خصومات في هذه الزيارة.")).FontSize(Fs(0.85f)).FontColor(Muted);
            }
            else
            {
                var max = d.Categories.Max(x => x.Deduction);
                c.Item().PaddingTop(R(0.5f), Mm).Column(list =>
                {
                    list.Spacing(R(0.6f), Mm);
                    foreach (var cat in d.Categories)
                    {
                        list.Item().Column(item =>
                        {
                            item.Item().PaddingBottom(R(0.25f), Mm).Row(hr =>
                            {
                                hr.Spacing(R(0.5f), Mm);
                                hr.RelativeItem().Text(cat.Name).FontSize(Fs(0.82f)).SemiBold();
                                hr.AutoItem().Text(Ltr(Minus(cat.Deduction))).FontSize(Fs(0.82f)).Bold();
                            });
                            item.Item().Height(R(0.55f), Mm).Background(Soft).CornerRadius(R(0.3f), Mm).Row(bar =>
                            {
                                var fraction = max == 0 ? 0 : (int)Math.Round((double)(cat.Deduction / max) * 1000);
                                if (fraction > 0) bar.RelativeItem(fraction).Background(CategoryBarColor).CornerRadius(R(0.3f), Mm);
                                if (fraction < 1000) bar.RelativeItem(1000 - fraction);
                            });
                        });
                    }
                });
            }

            // .rb-foot-total: dashed top border, label + red total.
            c.Item().PaddingTop(R(0.75f), Mm).LineHorizontal(Px, Mm).LineColor(Line).LineDashPattern(new[] { 1.2f, 1.2f }, Mm);
            c.Item().PaddingTop(R(0.6f), Mm).Row(footRow =>
            {
                footRow.RelativeItem().Text(UiText.T("إجمالي الخصم")).FontSize(Fs(0.78f)).FontColor(Muted);
                footRow.AutoItem().Text(Ltr(Minus(d.TotalDeduction) + " " + UiText.T("نقطة"))).FontSize(Fs(0.78f)).Bold().FontColor(Bad);
            });
        });
    }

    // ── tables (.rb-tbl) ────────────────────────────────────────────────────────────────────
    // The section title sits INSIDE the card, above the table, as on the web. It is part of the
    // table's repeated header, so it can never be left alone at the bottom of a page (the table
    // only starts where its header AND a first row fit), and a continuation page re-states it
    // with "(تابع)".

    private static IContainer TableCard(IContainer c) => CardBox(c, 0.85f);

    private static void TableTitle(IContainer c, string title) =>
        c.PaddingTop(R(0.9f), Mm).PaddingHorizontal(R(1), Mm).PaddingBottom(R(0.75f), Mm).Column(x =>
        {
            x.Item().ShowOnce().Element(e => SectionTitle(e, title));
            x.Item().SkipOnce().Element(e => SectionTitle(e, title + " " + UiText.T("(تابع)")));
        });

    private static void SectionTitle(IContainer c, string text) => c.Row(row =>
    {
        row.Spacing(R(0.5f), Mm);
        row.ConstantItem(4 * Px, Mm).AlignMiddle().Height(R(1.15f), Mm).Background(Accent).CornerRadius(2 * Px, Mm);
        row.RelativeItem().AlignMiddle().Text(text).FontSize(Fs(1)).ExtraBold().FontColor(Primary);
    });

    private static IContainer Th(IContainer c) =>
        c.Background(Soft).BorderBottom(2 * Px, Mm).BorderColor(Accent).PaddingVertical(R(0.55f), Mm).PaddingHorizontal(R(0.65f), Mm)
            .DefaultTextStyle(t => t.FontSize(Fs(0.75f)).Bold().FontColor(Primary));

    // A body cell never splits across pages (ShowEntire): a row that doesn't fit moves whole.
    private static IContainer Td(IContainer c, bool last = false) =>
        c.BorderBottom(last ? 0 : Px, Mm).BorderColor(Line).PaddingVertical(R(0.55f), Mm).PaddingHorizontal(R(0.65f), Mm)
            .DefaultTextStyle(t => t.FontSize(Fs(0.85f))).ShowEntire();

    // 2026-10-01 redesign: # | معيار الجودة | الإجراء والمسؤول | التكرار — the "المرصود" and
    // deduction columns and the "إجمالي الخصم" row are gone. Mirrors the .rb-failed table in
    // _AuditReportDesignB.cshtml (same PdfFailedRow, same order/colors/wording). The action and
    // repeat columns are fixed-width; the question column takes the rest. Every variable text is a
    // plain Text/Span (wraps), never AutoItem().
    private void FailedTable(IContainer container, ReportData d)
    {
        TableCard(container).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(R(2.2f), Mm);
                c.RelativeColumn();
                c.ConstantColumn(R(13), Mm);  // chip + ticket status badge on one line, sub-line wraps under it
                c.ConstantColumn(R(7), Mm);   // "أول مرة" / "First time" / "↻ المرة 12" on one line
            });

            table.Header(h =>
            {
                h.Cell().ColumnSpan(4).Element(c => TableTitle(c, UiText.T("جدول البنود المرصودة والإجراءات")));
                h.Cell().Element(Th).AlignCenter().Text("#");
                h.Cell().Element(Th).Text(UiText.T("معيار الجودة"));
                h.Cell().Element(Th).Text(UiText.T("الإجراء والمسؤول"));
                h.Cell().Element(Th).AlignCenter().Text(UiText.TContext("failed", "التكرار")); // "Repeat" — plain "التكرار" is visit recurrence
            });

            for (var i = 0; i < d.Failed.Count; i++)
            {
                var f = d.Failed[i];
                var last = i == d.Failed.Count - 1;

                table.Cell().Element(c => Td(c, last)).AlignCenter().Text(f.Seq.ToString(CultureInfo.InvariantCulture)).FontColor(Muted);

                table.Cell().Element(c => Td(c, last)).Column(col =>
                {
                    col.Item().Text(f.Question).SemiBold();
                    if (f.SeverityLabel is not null || f.CountText is not null)
                    {
                        // pills as inline elements of one text line, so they wrap like the web's flex-wrap row
                        col.Item().PaddingTop(R(0.3f), Mm).Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(Fs(0.72f)));
                            if (f.SeverityLabel is not null)
                                t.Element(TextInjectedElementAlignment.Middle).PaddingEnd(R(0.3f))
                                    .Element(e => Badge(e, f.SeverityLabel, f.SeverityColor, f.SeverityBg));
                            if (f.CountText is not null)
                                t.Element(TextInjectedElementAlignment.Middle).PaddingEnd(R(0.3f)).Element(CountPill(f));
                            if (f.CountCalcText is not null)
                                t.Element(TextInjectedElementAlignment.Middle).Element(CountCalcPill(f.CountCalcText));
                        });
                    }
                    if (f.Notes is not null)
                        col.Item().PaddingTop(R(0.2f), Mm).Text(f.Notes).FontSize(Fs(0.72f)).FontColor(Muted);
                });

                table.Cell().Element(c => Td(c, last)).Column(col =>
                {
                    col.Item().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(Fs(0.72f)));
                        t.Element(TextInjectedElementAlignment.Middle)
                            .Element(e => Chip(e, f.ActionLabel, f.ActionColor, f.ActionBg, ReportIcons.ForAction(f.Action, f.ActionColor)));
                    });
                    if (f.ActionSub is not null)
                        col.Item().PaddingTop(R(0.25f), Mm).Text(f.ActionSub).FontSize(Fs(0.72f)).FontColor(Muted);
                });

                table.Cell().Element(c => Td(c, last)).AlignTop().AlignCenter()
                    .Element(e => Chip(e, f.RepeatLabel, f.RepeatColor, f.RepeatBg, f.IsRepeat ? ReportIcons.Repeat(f.RepeatColor) : null));
            }

            if (d.Failed.Count == 0)
            {
                table.Cell().ColumnSpan(4).Element(c => Td(c, last: true)).PaddingVertical(R(0.95f), Mm).AlignCenter()
                    .Text(UiText.T("لا توجد بنود مخالفة — كل البنود مطابقة.")).FontColor(Muted);
            }
        });
    }

    /// <summary>"العدد المرصود: {n}" pill (.rb-count): low-gray pill, the number bold red.</summary>
    private static Action<IContainer> CountPill(PdfFailedRow f) => container =>
        container.UiDirection().Background(LowBg).CornerRadius(R(1), Mm).PaddingVertical(R(0.1f), Mm).PaddingHorizontal(R(0.65f), Mm)
            .Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(Fs(0.72f)).SemiBold().LineHeight(1.5f).FontColor(LowInk));
                t.Span(f.CountPrefix);
                t.Span(" " + Ltr(f.CountText!)).ExtraBold().FontColor(Bad);
                t.Span(f.CountSuffix);
            });

    /// <summary>2026-10-09: «الخصم: 3 × 10 = 30» pill (.rb-count-calc): low-gray pill, red text.
    /// The numbers are already bidi-isolated in AuditPdfData.CountCalcText.</summary>
    private static Action<IContainer> CountCalcPill(string text) => container =>
        container.UiDirection().Background(LowBg).CornerRadius(R(1), Mm).PaddingVertical(R(0.1f), Mm).PaddingHorizontal(R(0.65f), Mm)
            .Text(text).FontSize(Fs(0.72f)).SemiBold().LineHeight(1.5f).FontColor(Bad);

    /// <summary>A Badge with an optional leading SVG icon (.rb-chip / .rb-ic — ReportIcons; the
    /// Cairo font has none of ✓ ↻ and the "!" is a path too since 2026-10-01 later so all chips
    /// align alike). The icon is a Row item, not an element injected into the text: injected there
    /// it was drawn at the END of the label and above its middle. The label is a fixed short UI
    /// string (never user text; the longest, "Ticket #n created", fits the 13rem column), so AutoItem is safe.</summary>
    private static void Chip(IContainer container, string label, string color, string bg, string? iconSvg)
    {
        var box = container.UiDirection().Background(bg).CornerRadius(R(1), Mm).PaddingVertical(R(0.1f), Mm).PaddingHorizontal(R(0.65f), Mm);
        void Label(TextDescriptor t)
        {
            t.DefaultTextStyle(s => s.FontSize(Fs(0.72f)).SemiBold().LineHeight(1.5f).FontColor(color));
            t.Span(label);
        }

        if (iconSvg is null)
        {
            box.Text(Label);
            return;
        }

        box.Row(row =>
        {
            row.Spacing(R(0.25f), Mm);
            row.ConstantItem(R(0.8f), Mm).AlignMiddle().Height(R(0.8f), Mm).Svg(iconSvg).FitArea();
            row.AutoItem().AlignMiddle().Text(Label);
        });
    }

    private void TicketsTable(IContainer container, ReportData d)
    {
        // "النوع" is sized to its longest single word so a type name like "Maintenance" never
        // breaks mid-word (QuestPDF only breaks inside a word that is wider than its column).
        // ~0.6em per Latin character at the body size is a safe upper estimate for Cairo.
        var longestWord = d.Tickets
            .SelectMany(t => t.TypeName.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(w => w.Length).DefaultIfEmpty(0).Max();
        var typeColumn = Math.Clamp(longestWord * 0.6f * R(0.85f) + 2 * R(0.65f), R(5), R(10));

        TableCard(container).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(R(3.2f), Mm);
                c.ConstantColumn(typeColumn, Mm);
                c.RelativeColumn();
                c.ConstantColumn(R(5.5f), Mm);
                c.ConstantColumn(R(7), Mm);
            });

            table.Header(h =>
            {
                h.Cell().ColumnSpan(5).Element(c => TableTitle(c, UiText.T("التذاكر الصادرة عن هذه الزيارة — {0} تذكرة، {1} مفتوحة", d.TicketsCount, d.OpenTicketsCount)));
                h.Cell().Element(Th).Text("#");
                h.Cell().Element(Th).Text(UiText.T("النوع"));
                h.Cell().Element(Th).Text(UiText.T("الوصف"));
                h.Cell().Element(Th).AlignCenter().Text(UiText.T("الخطورة"));
                h.Cell().Element(Th).AlignCenter().Text(UiText.T("الحالة"));
            });

            for (var i = 0; i < d.Tickets.Count; i++)
            {
                var t = d.Tickets[i];
                var last = i == d.Tickets.Count - 1;
                table.Cell().Element(c => Td(c, last)).Text(Ltr(t.Reference)).Bold().FontColor(Primary);
                table.Cell().Element(c => Td(c, last)).Text(t.TypeName);
                table.Cell().Element(c => Td(c, last)).Text(t.Description);
                // AlignTop + AlignCenter: the badge keeps its own small size (vertical-align: top)
                // instead of stretching to the row height (was a tall oval in the 2026-09-29 PDF).
                table.Cell().Element(c => Td(c, last)).AlignTop().AlignCenter().Element(e => Badge(e, t.SeverityLabel, t.SeverityColor, t.SeverityBg));
                table.Cell().Element(c => Td(c, last)).AlignTop().AlignCenter().Element(e => Badge(e, t.StatusLabel, t.StatusColor, t.StatusBg));
            }

            if (d.Tickets.Count == 0)
                table.Cell().ColumnSpan(5).Element(c => Td(c, last: true)).PaddingVertical(R(0.95f), Mm).AlignCenter()
                    .Text(UiText.T("لم تصدر أي تذاكر عن هذه الزيارة.")).FontColor(Muted);
        });
    }

    private static void Badge(IContainer container, string label, string color, string bg)
    {
        container.Background(bg).CornerRadius(R(1), Mm).PaddingVertical(R(0.1f), Mm).PaddingHorizontal(R(0.65f), Mm)
            .Text(label).FontSize(Fs(0.72f)).SemiBold().LineHeight(1.5f).FontColor(color);
    }

    // ── evidence photos (.rb-phgrid / .rb-ph) ───────────────────────────────────────────────

    // Same as the web at desktop width (.rb-phgrid: 4 columns from 1280px, as in the reference
    // screenshot). Was 3 in the PDF (2026-09-26).
    private const int PhotosPerRow = 4;

    /// <summary>The photos card holding photo rows [from..to] (inclusive; none when to &lt; from), as
    /// the ClosingSection draws it on one page. continued = an earlier page already showed the first
    /// rows, so the title gets "(تابع)". Each page's part is a closed card, like a table continuation.
    /// Outer spacer columns = the grid's 1rem side padding; cell padding = half the .85rem gap.</summary>
    private void PhotosCard(IContainer container, List<List<PdfPhotoSlot>> rows, int from, int to, bool continued)
    {
        var title = UiText.T("صور المخالفات المرصودة");
        if (continued) title += " " + UiText.T("(تابع)");
        var gap = R(0.85f);
        TableCard(container).Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(R(1) - gap / 2, Mm);
                for (var i = 0; i < PhotosPerRow; i++) c.RelativeColumn();
                c.ConstantColumn(R(1) - gap / 2, Mm);
            });

            table.Cell().ColumnSpan(PhotosPerRow + 2).PaddingTop(R(0.9f), Mm).PaddingHorizontal(R(1), Mm).PaddingBottom(R(0.75f), Mm)
                .Element(c => SectionTitle(c, title));

            if (rows.Count == 0)
            {
                table.Cell().ColumnSpan(PhotosPerRow + 2).PaddingHorizontal(R(1.5f), Mm).PaddingBottom(R(1.5f), Mm).AlignCenter()
                    .Text(UiText.T("لا توجد صور مرفقة بالمخالفات في هذه الزيارة.")).FontSize(Fs(0.85f)).FontColor(Muted);
                return;
            }

            for (var r = from; r <= to; r++)
            {
                var photos = rows[r];
                var top = r == from ? R(0.9f) - R(0.75f) : gap; // the title already leaves .75rem under itself
                var bottom = r == to ? R(0.75f) : 0; // web 1rem; see "PDF-only compacting"
                table.Cell();
                for (var i = 0; i < PhotosPerRow; i++)
                {
                    var cell = table.Cell().PaddingTop(top, Mm).PaddingBottom(bottom, Mm).PaddingHorizontal(gap / 2, Mm);
                    if (i < photos.Count)
                    {
                        var photo = photos[i];
                        cell.Element(x => PhotoCard(x, photo));
                    }
                }
                table.Cell();
            }
        });
    }

    private void PhotoCard(IContainer container, PdfPhotoSlot p)
    {
        CardBox(container, 0.85f).Column(c =>
        {
            // 4:3 like the web (.rb-ph .img aspect-ratio); the bytes were cover-cropped to 4:3 in
            // GeneratePdfAsync, so FitArea fills the whole box.
            c.Item().AspectRatio(4f / 3f).Background(Soft).AlignCenter().AlignMiddle().Element(img =>
            {
                if (p.ImageBytes is not null)
                    img.Image(p.ImageBytes).FitArea();
                else
                    img.Text(UiText.T("الصورة غير متوفرة")).FontSize(Fs(0.72f)).FontColor("#6F8B7F");
            });
            c.Item().BorderTop(Px, Mm).BorderColor(Line).PaddingVertical(R(0.6f), Mm).PaddingHorizontal(R(0.75f), Mm).Column(cap =>
            {
                cap.Item().Row(r =>
                {
                    r.Spacing(R(0.5f), Mm);
                    var pn = R(1.35f);
                    r.ConstantItem(pn, Mm).AlignTop().Height(pn, Mm).Background(Primary).CornerRadius(pn / 2, Mm)
                        .AlignCenter().AlignMiddle().Text(p.Seq.ToString(CultureInfo.InvariantCulture)).FontSize(Fs(0.72f)).Bold().LineHeight(1).FontColor(Colors.White);
                    // 2026-09-26: ONLY the supervisor's note for this answer — never the question text
                    // (user: "قولنا نسيب بس الملاحظة"). No note → a muted placeholder. Clamped to 4 lines
                    // so a long note can't blow up the card.
                    r.RelativeItem().Text(t =>
                    {
                        t.ClampLines(4, "…");
                        t.DefaultTextStyle(s => s.LineHeight(1.4f));
                        if (p.Caption is not null)
                            t.Span(p.Caption).FontSize(Fs(0.8f)).SemiBold();
                        else
                            t.Span(UiText.T("لا توجد ملاحظة من المشرف")).FontSize(Fs(0.75f)).FontColor(Muted);
                    });
                });
                // 2026-09-29: no category/deduction line under the note any more (web and PDF).
            });
        });
    }

    /// <summary>Center-crops a photo to the given width/height ratio (CSS object-fit: cover) and
    /// re-encodes it as a JPEG no larger than needed for a ~52mm card. Any decode failure returns
    /// the original bytes — a bad photo must never break the whole export.</summary>
    private byte[] CoverCrop(byte[] bytes, float ratio)
    {
        try
        {
            using var img = SharpImage.Load(bytes);
            int w = img.Width, h = img.Height;
            var cropW = w;
            var cropH = (int)Math.Round(w / ratio);
            if (cropH > h)
            {
                cropH = h;
                cropW = (int)Math.Round(h * ratio);
            }
            var rect = new SixLabors.ImageSharp.Rectangle((w - cropW) / 2, (h - cropH) / 2, cropW, cropH);
            img.Mutate(x =>
            {
                x.Crop(rect);
                if (cropW > 900) x.Resize(900, (int)Math.Round(900 / ratio));
            });
            using var ms = new MemoryStream();
            img.Save(ms, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 85 });
            return ms.ToArray();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not crop a report photo for the PDF; using it uncropped.");
            return bytes;
        }
    }

    // ── closing section: photos → note → signatures (2026-09-29, later) ──────────────────────
    // The signature block must never start a page on its own (production audit #20: page 3 held
    // only the signatures after they didn't fit under the note on page 2). A fixed EnsureSpace
    // estimate can't work — photo rows and the note vary in height — so this dynamic component
    // measures the real content on each page and decides what goes together:
    //   1. everything left (remaining photo rows + note + signatures) fits → draw it all, done;
    //   2. all remaining photo rows fit but the ending doesn't → draw the rows; the note moves to
    //      the next page together with the signatures (never the signatures alone);
    //   3. not even all rows fit → draw as many rows as fit, but never the LAST row — it waits and
    //      moves with the note and signatures, so the final page reads photos → note → signatures;
    //   4. nothing fits (not even one row) → leave this page and start the next one;
    //   5. only on a fresh page that still can't hold the ending (extremely tall ending) fall back to
    //      drawing whatever rows fit, then the rest.
    // With no photos the unit is [empty-photos card + note + signatures]. Each page's part of the
    // photos card is a closed card; a continuation gets "(تابع)" like the tables.

    private readonly record struct ClosingState(int Next, bool Started, bool Deferred);

    private sealed class ClosingSection : IDynamicComponent<ClosingState>
    {
        private readonly AuditPdfService _pdf;
        private readonly ReportData _d;
        private readonly List<List<PdfPhotoSlot>> _rows;

        public ClosingSection(AuditPdfService pdf, ReportData d)
        {
            _pdf = pdf;
            _d = d;
            _rows = Chunk(d.Photos, PhotosPerRow);
            State = new ClosingState(0, false, false);
        }

        public ClosingState State { get; set; }

        public DynamicComponentComposeResult Compose(DynamicContext context)
        {
            var available = context.AvailableSize.Height + 0.5f; // rounding tolerance (points)
            var n = _rows.Count;
            var from = State.Next;
            var started = State.Started;

            IDynamicElement Build(int to, bool withEnding) =>
                context.CreateElement(c => _pdf.ClosingSlice(c, context.AvailableSize.Width, _d, _rows, from, to, started, withEnding));

            DynamicComponentComposeResult Draw(IDynamicElement e, int next, bool more)
            {
                State = new ClosingState(next, true, false);
                return new DynamicComponentComposeResult { Content = e, HasMoreContent = more };
            }

            // 1. the whole remaining ending fits here
            var all = Build(n - 1, true);
            if (all.Size.Height <= available)
                return Draw(all, n, false);

            // 2. all remaining rows fit but the ending doesn't: the rows stay here, and the note moves
            //    with the signatures to the next page (the smallest move that keeps them company)
            if (n > 0 ? from <= n - 1 : !started)
            {
                var rowsOnly = Build(n - 1, false);
                if (rowsOnly.Size.Height <= available)
                    return Draw(rowsOnly, n, true);
            }

            // 3. not even all rows fit: draw what fits, but never the LAST row — it moves with the
            //    note and signatures, so the final page reads photos → note → signatures
            for (var to = n - 2; to >= from; to--)
            {
                var part = Build(to, false);
                if (part.Size.Height <= available)
                    return Draw(part, to + 1, true);
            }

            // 4. nothing fits: continue on the next page (once)
            if (!State.Deferred)
            {
                State = State with { Deferred = true };
                return new DynamicComponentComposeResult { Content = context.CreateElement(_ => { }), HasMoreContent = true };
            }

            // 5. fresh page and the ending still doesn't fit — draw what rows fit, then the rest
            for (var to = n - 1; to >= from; to--)
            {
                var part = Build(to, false);
                if (part.Size.Height <= available)
                    return Draw(part, to + 1, true);
            }
            return Draw(Build(from - 1, true), n, false); // no rows left: the note + signatures alone
        }
    }

    /// <summary>One page's part of the closing section: the photos card with rows [from..to] (or
    /// the empty-photos card), then — with withEnding — the note and the signatures. Built detached
    /// by the dynamic component, so width, direction and the default text style are set explicitly.</summary>
    private void ClosingSlice(IContainer container, float widthPt, ReportData d, List<List<PdfPhotoSlot>> rows,
        int from, int to, bool continued, bool withEnding)
    {
        var c = container.Width(widthPt).DefaultTextStyle(PageTextStyle);
        c = PdfDirection.IsLtr ? c.ContentFromLeftToRight() : c.ContentFromRightToLeft();
        c.Column(col =>
        {
            var card = to >= from || (rows.Count == 0 && !continued);
            if (card)
                col.Item().Element(x => PhotosCard(x, rows, from, to, continued));
            if (!withEnding)
                return;
            col.Item().PaddingTop(card ? ClosingGap : 0, Mm).Element(NoteBox);
            col.Item().PaddingTop(ClosingGap, Mm).Element(x => Signatures(x, d));
        });
    }

    // PDF-only compacting of the ending (web: 1rem gaps, photos-card bottom padding 1rem, note padding
    // .75rem + line-height 1.5, signature box padding .85rem, signing space 2.25rem) → gaps .5rem, card
    // bottom .75rem, note .5rem + 1.35, box .55rem, signing space 1.3rem: ~12mm shorter, so the ending
    // more often fits on the current page (report 14 missed by ~11mm). The keep-together rule above is
    // the guarantee; this only makes the extra page rarer.
    private static readonly float ClosingGap = R(0.5f);

    private static TextStyle PageTextStyle(TextStyle t) => t.FontFamily(Font).FontSize(Fs(1)).LineHeight(1.5f).FontColor(Ink);

    // ── policy note (.rb-note) ──────────────────────────────────────────────────────────────

    private void NoteBox(IContainer container)
    {
        container.Background(NoteBg).Border(Px, Mm).BorderColor(NoteBorder).CornerRadius(R(0.85f), Mm)
            .PaddingVertical(R(0.5f), Mm).PaddingHorizontal(R(1), Mm)
            .Row(row =>
            {
                row.Spacing(R(0.6f), Mm);
                var ic = R(1.15f);
                row.ConstantItem(ic, Mm).PaddingTop(R(0.1f), Mm).AlignTop().Height(ic, Mm)
                    .Border(1.5f * Px, Mm).BorderColor(NoteIcon).CornerRadius(ic / 2, Mm)
                    .AlignCenter().AlignMiddle().Text("!").FontSize(Fs(0.75f)).ExtraBold().LineHeight(1).FontColor(NoteInk);
                row.RelativeItem().Text(UiText.T("يرجى العمل على إغلاق كافة المخالفات المرصودة خلال المهلة المحددة لكل تذكرة، مع العلم أن أي تأخير في الإغلاق سيتم رصده ضمن تقييم أداء الفرع."))
                    .FontSize(Fs(0.85f)).Medium().LineHeight(1.35f).FontColor(NoteInk);
            });
    }

    // ── signatures (.rb-sigs) ──────────────────────────────────────────────────────────────

    private void Signatures(IContainer container, ReportData d)
    {
        // 2026-09-29: two boxes only (the stamp box is gone) — supervisor at the start edge, branch
        // manager flush with the end edge, empty space between: 40% / 20% / 40%, like the web's
        // .rb-sig { flex: 0 1 40% } + justify-content: space-between. The Row follows the page
        // direction set in SetUpPage (PdfDirection.IsLtr), so the English PDF is mirrored.
        container.Row(row =>
        {
            row.RelativeItem(2).Element(c => SigBox(c, UiText.T("المشرف — مشرف تدقيق"), d.SupervisorName, UiText.T("التوقيع"), Ltr(d.VisitDate)));
            row.RelativeItem(1);
            row.RelativeItem(2).Element(c => SigBox(c, UiText.T("مدير الفرع"), d.ManagerName ?? "—", UiText.T("التوقيع"), UiText.T("التاريخ: ....../....../......")));
        });
    }

    private void SigBox(IContainer container, string role, string name, string leftLabel, string rightValue)
    {
        CardBox(container, 0.85f).PaddingVertical(R(0.55f), Mm).PaddingHorizontal(R(1), Mm)
            .Column(c =>
            {
                c.Item().Text(role).FontSize(Fs(0.75f)).FontColor(Muted);
                c.Item().PaddingTop(R(0.1f), Mm).Text(name).FontSize(Fs(0.95f)).Bold();
                c.Item().PaddingTop(R(1.3f), Mm).BorderTop(Px, Mm).BorderColor(Ink).PaddingTop(R(0.25f), Mm).Row(r =>
                {
                    r.Spacing(R(0.5f), Mm);
                    r.RelativeItem().Text(leftLabel).FontSize(Fs(0.72f)).FontColor(Muted);
                    r.AutoItem().Text(rightValue).FontSize(Fs(0.72f)).FontColor(Muted);
                });
            });
    }

    // ── shared page chrome ────────────────────────────────────────────────────────────────

    private void SetUpPage(PageDescriptor page, PdfWatermark? watermark)
    {
        page.Size(PageSizes.A4);
        page.PageColor(Bg);
        if (PdfDirection.IsLtr) page.ContentFromLeftToRight(); else page.ContentFromRightToLeft(); // 2026-09-27: English PDF is mirrored (see PdfDirection)
        // Web body line-height is 1.5 (Tailwind preflight); Cairo's own default line box is ~1.9em.
        page.DefaultTextStyle(PageTextStyle);
        // strip (11mm) + its own 15mm padding = 26mm right margin, matching the template's .inner/.footer math.
        if (PdfDirection.IsLtr) page.MarginLeft(26, Mm); else page.MarginRight(26, Mm);
        if (PdfDirection.IsLtr) page.MarginRight(15, Mm); else page.MarginLeft(15, Mm);
        page.MarginTop(11, Mm);    // every page, so continuation pages never start flush at the top edge
        page.MarginBottom(10, Mm); // footer sits above this

        page.Foreground().Layers(l =>
        {
            // The foreground spans the whole physical page (every page, including QuestPDF's
            // auto-continuation pages), so it needs a primary layer that fills it.
            l.PrimaryLayer();

            // Watermark (2026-09-26): centered in the content area (same side margins as the
            // content; 20mm top/bottom), fit-contain inside at most 130×170mm so it never spills
            // past the margins. Deliberately drawn in the foreground at a low, admin-set opacity (CompanySettings.WatermarkOpacityPercent) rather
            // than behind the content: the report's cards and tables have opaque white fills, so
            // a watermark underneath them would be hidden over most of the page. Faded it still
            // reads as a faint "behind" mark and text/table contrast is essentially unchanged.
            // The foreground is not affected by the page margins, so these paddings are from the
            // physical page edges.
            if (watermark is not null)
            {
                var slot = l.Layer().PaddingEnd(15).PaddingStart(26).PaddingVertical(20, Mm)
                    .AlignCenter().AlignMiddle().MaxWidth(130, Mm).MaxHeight(170, Mm);
                if (watermark.Svg is not null)
                    slot.Svg(watermark.Svg).FitArea();
                else
                    slot.Image(watermark.Png!).FitArea();
            }

            // decorative right-edge band, full page height, independent of content margins.
            // Same element chain as before the watermark existed, so the band renders exactly as it did.
            l.Layer().Width(11, Mm).AlignStart().Background(Primary).BorderEnd(1.2f).BorderColor(Accent);
        });
    }

    /// <summary>Running header for pages 2+ (page.Header().SkipOnce()): report title — branch,
    /// report number · visit date, accent rule underneath.</summary>
    private void RunHeader(IContainer container, ReportData d)
    {
        container.PaddingBottom(R(0.5f), Mm).BorderBottom(2 * Px, Mm).BorderColor(Accent).PaddingBottom(R(0.4f), Mm).Row(row =>
        {
            row.Spacing(R(1), Mm);
            row.RelativeItem().AlignBottom().Text(UiText.T("تقرير زيارة فرع — {0}", d.BranchName)).FontSize(Fs(0.95f)).ExtraBold().FontColor(Primary);
            row.AutoItem().AlignBottom().Text(UiText.T("رقم التقرير {0} · {1}", Ltr("#" + d.AuditId), Ltr(d.VisitDate))).FontSize(Fs(0.75f)).FontColor(Muted);
        });
    }

    private void Footer(PageDescriptor page, ReportData d)
    {
        page.Footer().Column(col =>
        {
            col.Item().PaddingBottom(2.5f, Mm).BorderTop(0.25f, Mm).BorderColor(Line);
            col.Item().Row(row =>
            {
                row.RelativeItem().Text(UiText.T("سري — للاستخدام الداخلي")).FontSize(8).FontColor(Muted);
                row.RelativeItem().AlignCenter().Text(UiText.T("تقرير زيارة رقم {0} · {1}", Ltr(d.AuditId.ToString(CultureInfo.InvariantCulture)), d.BranchName)).FontSize(8).FontColor(Muted);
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
    }

    // ── SVG builders ──────────────────────────────────────────────────────────────────────
    // Text is intentionally NOT embedded in these SVGs — QuestPDF's Svg() doesn't pick up our
    // registered font for in-SVG text (confirmed: renders as tofu boxes); every numeral shown
    // over a ring/donut is drawn as a separate Text element layered on top instead.

    /// <summary>Multi-segment donut: one arc per non-zero slice, using the same cumulative
    /// dashoffset technique the source template uses (verified against its own sample markup).</summary>
    private static string DonutSvg(IReadOnlyList<PdfSeveritySlice> slices)
    {
        const double r = 21, c = 30, strokeWidth = 9;
        var circumference = 2 * Math.PI * r;
        var total = slices.Sum(s => s.Count);
        var inv = CultureInfo.InvariantCulture;
        var circles = new System.Text.StringBuilder();
        double cumulative = 0;

        foreach (var s in slices)
        {
            if (s.Count <= 0 || total <= 0) continue;
            var len = circumference * s.Count / total;
            circles.Append($"""<circle cx="{c}" cy="{c}" r="{r}" fill="none" stroke="{s.Color}" stroke-width="{strokeWidth.ToString(inv)}" stroke-dasharray="{len.ToString("0.00", inv)} {(circumference - len).ToString("0.00", inv)}" stroke-dashoffset="{(-cumulative).ToString("0.00", inv)}" transform="rotate(-90 {c} {c})"/>""");
            cumulative += len;
        }

        if (circles.Length == 0)
            circles.Append($"""<circle cx="{c}" cy="{c}" r="{r}" fill="none" stroke="{Soft}" stroke-width="{strokeWidth.ToString(inv)}"/>""");

        return $"""<svg width="27mm" height="27mm" viewBox="0 0 60 60" xmlns="http://www.w3.org/2000/svg">{circles}</svg>""";
    }

    // ── formatting helpers ────────────────────────────────────────────────────────────────

    /// <summary>Wraps text in a Unicode LTR isolate so numbers/emails/phones don't get reordered
    /// by the surrounding right-to-left text.</summary>
    private static string Ltr(string s) => "⁦" + s + "⁩";

    private static string Minus(decimal v) => "−" + v.ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>
/// 2026-09-27: the report was laid out right-to-left with physical sides (band + wide margin on
/// the right, numbers pinned left). "Start"/"End" keep exactly those calls for the Arabic PDF and
/// mirror them for the English (LTR) one, which follows the UI language (UiLanguage.IsEnglish).
/// </summary>
internal static class PdfDirection
{
    public static bool IsLtr => UiLanguage.IsEnglish;

    public static IContainer AlignStart(this IContainer c) => IsLtr ? c.AlignLeft() : c.AlignRight();
    public static IContainer AlignEnd(this IContainer c) => IsLtr ? c.AlignRight() : c.AlignLeft();

    public static IContainer PaddingStart(this IContainer c, float mm) => IsLtr ? c.PaddingLeft(mm, Unit.Millimetre) : c.PaddingRight(mm, Unit.Millimetre);
    public static IContainer PaddingEnd(this IContainer c, float mm) => IsLtr ? c.PaddingRight(mm, Unit.Millimetre) : c.PaddingLeft(mm, Unit.Millimetre);

    public static IContainer BorderEnd(this IContainer c, float mm) => IsLtr ? c.BorderRight(mm, Unit.Millimetre) : c.BorderLeft(mm, Unit.Millimetre);

    /// <summary>2026-10-01: an element injected into a Text (t.Element) does not inherit the page's
    /// content direction — re-state it, or an icon + Arabic label lays out left-to-right.</summary>
    public static IContainer UiDirection(this IContainer c) => IsLtr ? c.ContentFromLeftToRight() : c.ContentFromRightToLeft();
}
