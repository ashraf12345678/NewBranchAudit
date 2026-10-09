namespace BranchAudit.WebApi.Services;

/// <summary>
/// Registers the report's font (Cairo, SIL OFL — see Fonts/report/OFL.txt) with QuestPDF exactly
/// once per process. Singleton, not scoped: QuestPDF.Drawing.FontManager is a static/global
/// registry, so re-registering per request would be wasted work (and, in 2026.9, registering the
/// same family+weight twice is harmless but pointless).
///
/// The files were extracted from the client's "Design B — emerald" HTML template's embedded
/// @font-face data: URIs and converted woff2 → ttf, because QuestPDF's font loader reads
/// ttf/otf, not woff2. Both files declare the family name "Cairo" (Arabic and Latin subsets are
/// two separate font files that both self-report as "Cairo" — QuestPDF picks whichever subset
/// actually has the glyph for each character, same effect as the CSS unicode-range split in the
/// original template).
/// </summary>
public class AuditPdfFonts
{
    public const string Family = "Cairo";

    private static readonly object Lock = new();
    private static bool _registered;

    public AuditPdfFonts(IWebHostEnvironment env)
    {
        EnsureRegistered(env);
    }

    private static void EnsureRegistered(IWebHostEnvironment env)
    {
        lock (Lock)
        {
            if (_registered) return;

            var dir = Path.Combine(AppContext.BaseDirectory, "Fonts", "report");
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException($"Report fonts not found at {dir}. Expected 10 .ttf files (Fonts/report, copied by the csproj).");

            var files = Directory.GetFiles(dir, "*.ttf");
            if (files.Length < 10)
                throw new FileNotFoundException($"Report fonts incomplete: found {files.Length}/10 .ttf files in {dir}.");

            foreach (var file in files)
            {
                using var stream = File.OpenRead(file);
                QuestPDF.Drawing.FontManager.RegisterFontFromStream(stream);
            }

            _registered = true;
        }
    }
}
