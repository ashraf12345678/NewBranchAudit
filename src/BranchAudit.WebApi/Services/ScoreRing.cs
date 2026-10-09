using System.Globalization;
using System.Text;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// The report's headline score ring, shared by the live page (_AuditReportDesignB) and the PDF
/// (AuditPdfService) so both draw exactly the same geometry (2026-09-26).
///
/// A full-circle light-gray track, plus a tier-colored arc that starts at 12 o'clock and sweeps
/// clockwise for exactly <c>percent</c> of the circle. The arc uses round caps, and each cap
/// extends half the stroke width past the end of the dash — without correcting for that, 81%
/// looked like ~88% and the arc visibly overlapped its own start. So the dash is shortened by
/// one stroke width and shifted forward by half of one, which puts both rounded ends exactly on
/// the 0% and <c>percent</c> positions. 0% draws no arc; 100% draws a closed ring with no caps.
/// </summary>
public static class ScoreRing
{
    public const string TrackColor = "#E5E7EB"; // gray-200: neutral, readable on the white card

    private const double Size = 120, Center = 60, Radius = 50, Stroke = 11;

    /// <param name="sizeAttributes">Optional width/height attributes (the PDF needs a physical size;
    /// the web leaves them off so CSS sizes the ring).</param>
    public static string Svg(decimal percent, string color, string? sizeAttributes = null, string trackColor = TrackColor)
    {
        var inv = CultureInfo.InvariantCulture;
        var p = (double)Math.Clamp(percent, 0, 100);
        var circumference = 2 * Math.PI * Radius;
        string F(double v) => v.ToString("0.###", inv);

        var svg = new StringBuilder();
        svg.Append($"<svg {sizeAttributes} viewBox=\"0 0 {F(Size)} {F(Size)}\" xmlns=\"http://www.w3.org/2000/svg\">");
        svg.Append($"<circle cx=\"{F(Center)}\" cy=\"{F(Center)}\" r=\"{F(Radius)}\" fill=\"none\" stroke=\"{trackColor}\" stroke-width=\"{F(Stroke)}\"/>");

        if (p >= 100)
        {
            svg.Append($"<circle cx=\"{F(Center)}\" cy=\"{F(Center)}\" r=\"{F(Radius)}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"{F(Stroke)}\"/>");
        }
        else if (p > 0)
        {
            var arc = circumference * p / 100;
            // Very small scores (arc shorter than the cap itself) still show a small round dot.
            var dash = Math.Max(arc - Stroke, 0.01);
            svg.Append($"<circle cx=\"{F(Center)}\" cy=\"{F(Center)}\" r=\"{F(Radius)}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"{F(Stroke)}\" " +
                       $"stroke-linecap=\"round\" stroke-dasharray=\"{F(dash)} {F(circumference)}\" stroke-dashoffset=\"{F(-Stroke / 2)}\" " +
                       $"transform=\"rotate(-90 {F(Center)} {F(Center)})\"/>");
        }

        svg.Append("</svg>");
        return svg.ToString();
    }
}
