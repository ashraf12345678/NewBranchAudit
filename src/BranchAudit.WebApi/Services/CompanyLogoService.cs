using System.Xml;
using BranchAudit.WebApi.Localization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace BranchAudit.WebApi.Services;

/// <summary>A stored company image (logo or watermark), ready for either renderer. Svg is set for an SVG, PngBytes for a raster one (only when content was asked for).</summary>
public record CompanyLogo(string Url, bool IsSvg, byte[]? PngBytes, string? Svg);

public interface ICompanyLogoService
{
    Task<string?> GetLogoUrlAsync(CancellationToken cancellationToken = default);

    /// <summary>Null when no logo is set or its file is missing/unreadable (report falls back to the placeholder).</summary>
    Task<CompanyLogo?> GetLogoAsync(bool includeContent, CancellationToken cancellationToken = default);

    /// <summary>Validates, normalizes and stores the upload. Returns an Arabic error message, or null on success.</summary>
    Task<string?> SaveLogoAsync(IFormFile file, string? userId, CancellationToken cancellationToken = default);

    Task RemoveLogoAsync(string? userId, CancellationToken cancellationToken = default);

    // ── PDF watermark (2026-09-26) ──
    Task<string?> GetWatermarkUrlAsync(CancellationToken cancellationToken = default);

    /// <summary>PDF-ready watermark (already faded to the saved opacity), or null when none is set / the file is missing.</summary>
    Task<CompanyLogo?> GetWatermarkAsync(CancellationToken cancellationToken = default);

    /// <summary>2026-10-03: any image under wwwroot as-is (PNG/JPG bytes or SVG text) — null when the path is
    /// outside wwwroot, the file is missing or unreadable. Used by the assessment report PDF header.</summary>
    Task<CompanyLogo?> ReadImageAsync(string? webPath, CancellationToken cancellationToken = default);

    /// <summary>2026-10-03: the watermark pipeline (white knock-out, trim, fade) for any image under wwwroot at
    /// the given opacity (0–1). GetWatermarkAsync = this with the stored watermark + the saved opacity.</summary>
    Task<CompanyLogo?> GetFadedImageAsync(string webPath, float opacity, CancellationToken cancellationToken = default);

    Task<string?> SaveWatermarkAsync(IFormFile file, string? userId, CancellationToken cancellationToken = default);

    Task RemoveWatermarkAsync(string? userId, CancellationToken cancellationToken = default);

    /// <summary>Saved watermark opacity in percent (default when nothing is saved yet).</summary>
    Task<int> GetWatermarkOpacityPercentAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves the opacity (clamped to the allowed range) and returns the value actually stored.</summary>
    Task<int> SetWatermarkOpacityPercentAsync(int percent, string? userId, CancellationToken cancellationToken = default);

    /// <summary>2026-10-02: CompanySettings.ShowNextVisitToBranchManager (false when nothing is saved yet).</summary>
    Task<bool> GetShowNextVisitToBranchManagerAsync(CancellationToken cancellationToken = default);

    Task SetShowNextVisitToBranchManagerAsync(bool show, string? userId, CancellationToken cancellationToken = default);

    /// <summary>2026-10-02: CompanySettings.CompanyName (used in the WhatsApp onboarding messages), null when not set.</summary>
    Task<string?> GetCompanyNameAsync(CancellationToken cancellationToken = default);

    Task SetCompanyNameAsync(string? name, string? userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Company logo for the audit report header (2026-09-26).
///
/// The report's logo slot is a fixed square (PDF: 20×20mm; live page: 3.2rem). So that a logo
/// can never look stretched or cropped there, raster uploads (PNG/JPG) are normalized on save
/// to a <see cref="CanvasSize"/>×<see cref="CanvasSize"/> PNG using fit-contain: the whole
/// image is scaled to fit inside the square, keeping its aspect ratio, and the leftover area is
/// transparent padding. Nothing is cropped. SVGs are vector and scale without loss, so they are
/// stored as uploaded (after a safety check) and both renderers fit-contain them the same way.
/// </summary>
public class CompanyLogoService : ICompanyLogoService
{
    public const int CanvasSize = 512;
    public const long MaxBytes = 2 * 1024 * 1024;

    // Guards against decompression bombs: a small file can still declare enormous dimensions.
    private const int MaxSourceDimension = 8000;

    private static readonly string[] RasterExtensions = { ".png", ".jpg", ".jpeg" };

    private readonly IApplicationDbContext _context;
    private readonly IFileStorageService _storage;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<CompanyLogoService> _logger;

    public CompanyLogoService(IApplicationDbContext context, IFileStorageService storage, IWebHostEnvironment env, ILogger<CompanyLogoService> logger)
    {
        _context = context;
        _storage = storage;
        _env = env;
        _logger = logger;
    }

    public async Task<string?> GetLogoUrlAsync(CancellationToken cancellationToken = default) =>
        await _context.CompanySettings.AsNoTracking().Select(s => s.LogoUrl).FirstOrDefaultAsync(cancellationToken);

    public async Task<CompanyLogo?> GetLogoAsync(bool includeContent, CancellationToken cancellationToken = default)
    {
        var url = await GetLogoUrlAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(url)) return null;

        var path = ResolveSafePath(url);
        if (path is null || !File.Exists(path))
        {
            _logger.LogWarning("Company logo file {Url} is missing; the report will show the placeholder", url);
            return null;
        }

        var isSvg = url.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
        if (!includeContent) return new CompanyLogo(url, isSvg, null, null);

        // Content is only requested by the PDF, which shows the logo as a filled circle
        // (2026-09-26) — so hand it an already circle-clipped copy (the stored file is untouched).
        try
        {
            return isSvg
                ? new CompanyLogo(url, true, null, CircleClipSvg(await File.ReadAllTextAsync(path, cancellationToken)))
                : new CompanyLogo(url, false, await CircleClipPngAsync(path, cancellationToken), null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read company logo {Url}; the report will show the placeholder", url);
            return null;
        }
    }

    public async Task<string?> SaveLogoAsync(IFormFile file, string? userId, CancellationToken cancellationToken = default)
    {
        var (url, error) = await StoreUploadAsync(file, "company-logo", UiText.T("اختر ملف الشعار أولاً."),
            // Pad = fit-contain: scale to fit the square keeping the aspect ratio, then pad the
            // remainder. Never crops, never stretches.
            x => x.Resize(new ResizeOptions { Mode = ResizeMode.Pad, Size = new Size(CanvasSize, CanvasSize), PadColor = Color.Transparent }),
            cancellationToken);
        if (error is not null) return error;

        var settings = await GetOrCreateSettingsAsync(userId, cancellationToken);
        settings.LogoUrl = url;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Shared upload pipeline for the logo and the watermark: size/type checks, real-content check
    /// for PNG/JPG (a renamed file is rejected), decompression-bomb guard, EXIF auto-orient, then
    /// <paramref name="rasterTransform"/> and re-encode as PNG; SVGs are safety-checked and stored
    /// as uploaded. Returns the stored URL, or an Arabic error message.
    /// </summary>
    private async Task<(string? Url, string? Error)> StoreUploadAsync(IFormFile? file, string baseName, string emptyMessage,
        Action<IImageProcessingContext> rasterTransform, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0) return (null, emptyMessage);
        if (file.Length > MaxBytes) return (null, UiText.T("حجم الملف أكبر من 2 ميجابايت."));

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

        if (ext == ".svg")
        {
            string svg;
            using (var reader = new StreamReader(file.OpenReadStream()))
                svg = await reader.ReadToEndAsync(cancellationToken);

            var error = ValidateSvg(svg);
            if (error is not null) return (null, error);

            using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svg));
            return (await _storage.SaveAsync(ms, baseName + ".svg", "image/svg+xml", cancellationToken), null);
        }

        if (!RasterExtensions.Contains(ext))
            return (null, UiText.T("نوع الملف غير مدعوم — المسموح: PNG أو JPG أو SVG."));

        await using var input = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, cancellationToken);

        buffer.Position = 0;
        ImageInfo info;
        try { info = await Image.IdentifyAsync(buffer, cancellationToken); }
        catch (Exception) { return (null, UiText.T("الملف ليس صورة PNG أو JPG صالحة.")); }
        if (info.Width > MaxSourceDimension || info.Height > MaxSourceDimension)
            return (null, UiText.T("أبعاد الصورة كبيرة جداً (الحد الأقصى {0}×{0} بكسل).", MaxSourceDimension));

        buffer.Position = 0;
        using var image = await Image.LoadAsync<Rgba32>(buffer, cancellationToken);
        image.Mutate(x => rasterTransform(x.AutoOrient()));

        using var png = new MemoryStream();
        await image.SaveAsPngAsync(png, cancellationToken);
        png.Position = 0;
        return (await _storage.SaveAsync(png, baseName + ".png", "image/png", cancellationToken), null);
    }

    public async Task RemoveLogoAsync(string? userId, CancellationToken cancellationToken = default)
    {
        var settings = await _context.CompanySettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null || settings.LogoUrl is null) return;
        settings.LogoUrl = null;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync(cancellationToken);
    }

    // ── PDF watermark (2026-09-26) ─────────────────────────────────────────────────────────
    //
    // Stored as uploaded (raster downscaled to at most WatermarkMaxDimension, aspect kept, PNG so
    // transparency survives). The PDF copy is faded at render time to the opacity saved from the
    // Admin hub (CompanySettings.WatermarkOpacityPercent), so any uploaded image — even a fully
    // opaque, strongly colored one — ends up as a controlled, faint mark. The stored file itself is
    // never modified.

    /// <summary>Default opacity (%). History: fixed 8% → fixed 30% after user feedback ("needs to
    /// show a bit more", tested with their pale beige watermark) → admin-configurable, 2026-09-26.</summary>
    public const int DefaultWatermarkOpacityPercent = 30;

    /// <summary>Allowed range (%). Above ~60% the watermark starts to noticeably wash out text and
    /// tables it overlaps; below 5% it is effectively invisible.</summary>
    public const int MinWatermarkOpacityPercent = 5, MaxWatermarkOpacityPercent = 60;

    public static int ClampWatermarkOpacity(int percent) =>
        Math.Clamp(percent, MinWatermarkOpacityPercent, MaxWatermarkOpacityPercent);

    public async Task<int> GetWatermarkOpacityPercentAsync(CancellationToken cancellationToken = default)
    {
        var saved = await _context.CompanySettings.AsNoTracking().Select(s => (int?)s.WatermarkOpacityPercent).FirstOrDefaultAsync(cancellationToken);
        return ClampWatermarkOpacity(saved ?? DefaultWatermarkOpacityPercent);
    }

    public async Task<int> SetWatermarkOpacityPercentAsync(int percent, string? userId, CancellationToken cancellationToken = default)
    {
        var value = ClampWatermarkOpacity(percent);
        var settings = await GetOrCreateSettingsAsync(userId, cancellationToken);
        settings.WatermarkOpacityPercent = value;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync(cancellationToken);
        return value;
    }

    public async Task<bool> GetShowNextVisitToBranchManagerAsync(CancellationToken cancellationToken = default) =>
        await _context.CompanySettings.AsNoTracking().Select(s => s.ShowNextVisitToBranchManager).FirstOrDefaultAsync(cancellationToken);

    public async Task SetShowNextVisitToBranchManagerAsync(bool show, string? userId, CancellationToken cancellationToken = default)
    {
        var settings = await GetOrCreateSettingsAsync(userId, cancellationToken);
        settings.ShowNextVisitToBranchManager = show;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<string?> GetCompanyNameAsync(CancellationToken cancellationToken = default) =>
        await _context.CompanySettings.AsNoTracking().Select(s => s.CompanyName).FirstOrDefaultAsync(cancellationToken);

    public async Task SetCompanyNameAsync(string? name, string? userId, CancellationToken cancellationToken = default)
    {
        var settings = await GetOrCreateSettingsAsync(userId, cancellationToken);
        var trimmed = name?.Trim();
        settings.CompanyName = string.IsNullOrEmpty(trimmed) ? null : trimmed[..Math.Min(trimmed.Length, 200)];
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync(cancellationToken);
    }

    private const int WatermarkMaxDimension = 2000;
    private const int WatermarkPdfMaxDimension = 1200; // plenty for ~130mm on A4, keeps the PDF small

    public async Task<string?> GetWatermarkUrlAsync(CancellationToken cancellationToken = default) =>
        await _context.CompanySettings.AsNoTracking().Select(s => s.WatermarkUrl).FirstOrDefaultAsync(cancellationToken);

    public async Task<CompanyLogo?> GetWatermarkAsync(CancellationToken cancellationToken = default)
    {
        var url = await GetWatermarkUrlAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(url)) return null;
        var opacity = await GetWatermarkOpacityPercentAsync(cancellationToken) / 100f;
        return await GetFadedImageAsync(url, opacity, cancellationToken);
    }

    public async Task<CompanyLogo?> ReadImageAsync(string? webPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(webPath)) return null;
        var path = ResolveSafePath(webPath);
        if (path is null || !File.Exists(path)) return null;
        try
        {
            return webPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                ? new CompanyLogo(webPath, true, null, await File.ReadAllTextAsync(path, cancellationToken))
                : new CompanyLogo(webPath, false, await File.ReadAllBytesAsync(path, cancellationToken), null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read image {Url}", webPath);
            return null;
        }
    }

    public async Task<CompanyLogo?> GetFadedImageAsync(string webPath, float opacity, CancellationToken cancellationToken = default)
    {
        var url = webPath;
        var path = ResolveSafePath(url);
        if (path is null || !File.Exists(path))
        {
            _logger.LogWarning("Watermark file {Url} is missing; the PDF is generated without a watermark", url);
            return null;
        }

        try
        {
            if (url.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                return new CompanyLogo(url, true, null, FadeSvg(await File.ReadAllTextAsync(path, cancellationToken), opacity));

            using var image = await Image.LoadAsync<Rgba32>(path, cancellationToken);
            if (image.Width > WatermarkPdfMaxDimension || image.Height > WatermarkPdfMaxDimension)
                image.Mutate(x => x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(WatermarkPdfMaxDimension, WatermarkPdfMaxDimension) }));
            // Per column/row count of clearly visible artwork pixels, gathered in the same pass
            // (used by the trim below).
            var colCounts = new int[image.Width];
            var rowCounts = new int[image.Height];
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        ref var px = ref row[x];
                        // Knock out a white/near-white background (common in JPGs and "PNG on white"),
                        // so at this opacity it doesn't show as a pale box over the content:
                        // min channel ≥ 250 → fully transparent, 235–250 → feathered.
                        var min = Math.Min(px.R, Math.Min(px.G, px.B));
                        var keep = min >= 250 ? 0f : min > 235 ? (250 - min) / 15f : 1f;
                        if (keep * px.A / 255f >= 0.5f)
                        {
                            colCounts[x]++;
                            rowCounts[y]++;
                        }
                        px.A = (byte)(px.A * keep * opacity);
                    }
                }
            });

            // Trim empty margins, so the actual artwork — not the blank space around it — fills the
            // watermark area and is centered on the page.
            var bounds = ArtworkBounds(colCounts, rowCounts);
            if (bounds is { } b && (b.Width < image.Width || b.Height < image.Height))
                image.Mutate(x => x.Crop(b));

            using var ms = new MemoryStream();
            await image.SaveAsPngAsync(ms, cancellationToken);
            return new CompanyLogo(url, false, ms.ToArray(), null);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read watermark {Url}; the PDF is generated without a watermark", url);
            return null;
        }
    }

    public async Task<string?> SaveWatermarkAsync(IFormFile file, string? userId, CancellationToken cancellationToken = default)
    {
        var (url, error) = await StoreUploadAsync(file, "report-watermark", UiText.T("اختر ملف العلامة المائية أولاً."),
            x => x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(WatermarkMaxDimension, WatermarkMaxDimension) }),
            cancellationToken);
        if (error is not null) return error;

        var settings = await GetOrCreateSettingsAsync(userId, cancellationToken);
        settings.WatermarkUrl = url;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync(cancellationToken);
        return null;
    }

    public async Task RemoveWatermarkAsync(string? userId, CancellationToken cancellationToken = default)
    {
        var settings = await _context.CompanySettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null || settings.WatermarkUrl is null) return;
        settings.WatermarkUrl = null;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Bounding box of the artwork (null if none), plus a symmetric 2% margin. 2026-09-26 fix: the
    /// first version took the box of *every* non-transparent pixel, so a handful of almost-white
    /// stray pixels (28 in the user's watermark, e.g. a crop edge at the image's last column)
    /// stretched the box to one side — the oval then sat in the left half of the trimmed image and
    /// the watermark looked shifted left by ~2.7cm on the page. Now only clearly visible pixels
    /// count (≥50% coverage after the white knockout), and a column/row must hold at least ~0.3% of
    /// the image's other dimension (min 3) of them, which ignores specks and 1px edge lines.
    /// </summary>
    private static Rectangle? ArtworkBounds(int[] colCounts, int[] rowCounts)
    {
        int width = colCounts.Length, height = rowCounts.Length;
        var minPerCol = Math.Max(3, (int)Math.Round(height * 0.003));
        var minPerRow = Math.Max(3, (int)Math.Round(width * 0.003));
        var x0 = Array.FindIndex(colCounts, c => c >= minPerCol);
        var x1 = Array.FindLastIndex(colCounts, c => c >= minPerCol);
        var y0 = Array.FindIndex(rowCounts, c => c >= minPerRow);
        var y1 = Array.FindLastIndex(rowCounts, c => c >= minPerRow);
        if (x0 < 0 || y0 < 0) return null;

        var pad = (int)(Math.Max(width, height) * 0.02);
        var left = Math.Max(0, x0 - pad);
        var top = Math.Max(0, y0 - pad);
        var right = Math.Min(width - 1, x1 + pad);
        var bottom = Math.Min(height - 1, y1 + pad);
        return new Rectangle(left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>Wraps all of an (already validated) SVG's content in a group with the given opacity.</summary>
    private static string FadeSvg(string svg, float opacity)
    {
        var doc = System.Xml.Linq.XDocument.Parse(svg);
        var root = doc.Root!;
        var group = new System.Xml.Linq.XElement(root.Name.Namespace + "g",
            new System.Xml.Linq.XAttribute("opacity", opacity.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        group.Add(root.Nodes().ToList());
        root.RemoveNodes();
        root.Add(group);
        return root.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
    }

    private async Task<CompanySettings> GetOrCreateSettingsAsync(string? userId, CancellationToken cancellationToken)
    {
        var settings = await _context.CompanySettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is not null) return settings;
        settings = new CompanySettings { CreatedBy = userId };
        _context.CompanySettings.Add(settings);
        return settings;
    }

    /// <summary>
    /// SVG files are served from this site and can carry script, so only plain vector artwork is
    /// accepted: well-formed XML with an &lt;svg&gt; root and a viewBox (needed to scale it into the
    /// square slot), no DTD, no script/foreignObject, no on* event attributes, no javascript: URLs,
    /// and no references to external files.
    /// </summary>
    private static string? ValidateSvg(string svg)
    {
        var invalid = UiText.T("ملف SVG غير صالح أو يحتوي على عناصر غير مسموح بها (سكربت أو روابط خارجية).");
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(svg), settings);
            var sawRoot = false;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                var name = reader.LocalName.ToLowerInvariant();
                if (!sawRoot)
                {
                    if (name != "svg") return UiText.T("الملف ليس ملف SVG صالح.");
                    if (reader.GetAttribute("viewBox") is null)
                        return UiText.T("ملف SVG يجب أن يحتوي على viewBox حتى يمكن تحجيمه داخل خانة الشعار.");
                    sawRoot = true;
                }
                if (name is "script" or "foreignobject") return invalid;
                if (!reader.HasAttributes) continue;
                while (reader.MoveToNextAttribute())
                {
                    var attr = reader.LocalName.ToLowerInvariant();
                    var value = reader.Value.Trim();
                    if (attr.StartsWith("on")) return invalid;
                    if (value.Contains("javascript:", StringComparison.OrdinalIgnoreCase)) return invalid;
                    if (attr == "href" && !(value.StartsWith('#') || value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)))
                        return invalid;
                }
                reader.MoveToElement();
            }
            return sawRoot ? null : UiText.T("الملف ليس ملف SVG صالح.");
        }
        catch (XmlException)
        {
            return UiText.T("الملف ليس ملف SVG صالح.");
        }
    }

    /// <summary>
    /// Square logo → same-size PNG with everything outside the inscribed circle made transparent
    /// (1px anti-aliased edge). Used for the PDF, where the logo fills a round slot ("cover"); the
    /// live page does the same with CSS (border-radius 50% + object-fit: cover).
    /// </summary>
    private static async Task<byte[]> CircleClipPngAsync(string path, CancellationToken cancellationToken)
    {
        using var image = await Image.LoadAsync<Rgba32>(path, cancellationToken);
        var side = Math.Min(image.Width, image.Height);
        if (image.Width != image.Height)
            image.Mutate(x => x.Crop(new Rectangle((image.Width - side) / 2, (image.Height - side) / 2, side, side)));

        var radius = side / 2f;
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var dx = x + 0.5f - radius;
                    var dy = y + 0.5f - radius;
                    var coverage = Math.Clamp(radius - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0f, 1f);
                    if (coverage < 1f)
                        row[x].A = (byte)(row[x].A * coverage);
                }
            }
        });

        using var ms = new MemoryStream();
        await image.SaveAsPngAsync(ms, cancellationToken);
        return ms.ToArray();
    }

    /// <summary>
    /// Wraps an (already validated) SVG logo in a square 100×100 SVG that clips it to a circle,
    /// the original scaled to cover the square (preserveAspectRatio slice). If anything about the
    /// markup is unexpected, the original SVG is returned unchanged (still fit-contained).
    /// </summary>
    private static string CircleClipSvg(string svg)
    {
        try
        {
            var doc = System.Xml.Linq.XDocument.Parse(svg);
            var root = doc.Root!;
            root.SetAttributeValue("x", "0");
            root.SetAttributeValue("y", "0");
            root.SetAttributeValue("width", "100");
            root.SetAttributeValue("height", "100");
            root.SetAttributeValue("preserveAspectRatio", "xMidYMid slice");
            return "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\">" +
                   "<defs><clipPath id=\"logoCircle\"><circle cx=\"50\" cy=\"50\" r=\"50\"/></clipPath></defs>" +
                   "<g clip-path=\"url(#logoCircle)\">" + root.ToString(System.Xml.Linq.SaveOptions.DisableFormatting) + "</g></svg>";
        }
        catch (Exception)
        {
            return svg;
        }
    }

    private string? ResolveSafePath(string webPath)
    {
        if (string.IsNullOrWhiteSpace(_env.WebRootPath)) return null;
        var root = Path.GetFullPath(_env.WebRootPath);
        var full = Path.GetFullPath(Path.Combine(root, webPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
