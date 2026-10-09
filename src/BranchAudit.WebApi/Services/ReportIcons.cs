namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-01: the small icons in the failed-items table ("✓" corrected-on-site, ticket, "!" alert,
/// "↻" on a repeat pill), shared by the live page (_AuditReportDesignB, inline) and the PDF
/// (AuditPdfService, Svg element) so both draw the same shape. They are SVG paths, not text
/// glyphs, because the report font (Cairo) has neither character — QuestPDF would draw a tofu box
/// and the browser would fall back to a different-looking system font. Stroke-only paths (Lucide
/// "check" / "rotate-cw" geometry, 24×24); no &lt;text&gt;, which QuestPDF's SVG can't render.
/// </summary>
public static class ReportIcons
{
    public static string Check(string color) => Svg(color, "<path d=\"M20 6L9 17L4 12\"/>");

    public static string Repeat(string color) => Svg(color,
        "<path d=\"M21 12A9 9 0 1 1 12 3C14.52 3 16.93 4 18.74 5.74L21 8\"/><path d=\"M21 3V8H16\"/>");

    // 2026-10-01 (later): the ticket chip's icon (Lucide "ticket") and the alert chip's "!" — the
    // "!" used to be a text glyph, now a path like the others so all three chips line up the same.
    public static string Ticket(string color) => Svg(color,
        "<path d=\"M2 9A3 3 0 0 1 2 15V17A2 2 0 0 0 4 19H20A2 2 0 0 0 22 17V15A3 3 0 0 1 22 9V7A2 2 0 0 0 20 5H4A2 2 0 0 0 2 7Z\"/><path d=\"M13 5V7\"/><path d=\"M13 11V13\"/><path d=\"M13 17V19\"/>");

    public static string Alert(string color) => Svg(color, "<path d=\"M12 4V14\"/><path d=\"M12 19.5V20\"/>");

    /// <summary>The "الإجراء والمسؤول" chip icon for an action — same on the web and in the PDF.</summary>
    public static string ForAction(FailedAction action, string color) => action switch
    {
        FailedAction.Corrected => Check(color),
        FailedAction.Ticket => Ticket(color),
        _ => Alert(color)
    };

    private static string Svg(string color, string paths) =>
        $"<svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"{color}\" stroke-width=\"3\" stroke-linecap=\"round\" stroke-linejoin=\"round\" xmlns=\"http://www.w3.org/2000/svg\">{paths}</svg>";
}
