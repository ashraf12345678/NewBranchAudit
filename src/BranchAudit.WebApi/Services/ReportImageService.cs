using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;

namespace BranchAudit.WebApi.Services;

/// <summary>Result of resolving a report photo — Url is always usable in an &lt;img src&gt;/PDF context; Bytes is populated only when asked for.</summary>
public record ReportThumbnail(string Url, byte[]? Bytes);

/// <summary>
/// Generates and caches small, print/web-sized JPEG thumbnails of audit-evidence photos, used by
/// both the live report page (Views/Audits/_AuditReportDesignB) and the PDF export
/// (AuditPdfService/AuditPdfData) instead of the original upload.
///
/// 2026-09-22: added after two related production reports — the live report page taking a long
/// time to open with more than a few photos, and PDF export failing (only on the deployed/shared
/// host, not locally) for audits with photo evidence. Confirmed root cause: evidence photos are
/// saved at their original upload size — nothing anywhere resizes them
/// (LocalFileStorageService.SaveAsync just copies the stream as-is) — and the user confirmed these
/// are typically several MB each, straight from a phone camera. The live page was transferring
/// that in full per photo (slow); AuditPdfData.LoadImage was reading the full file into memory per
/// photo to embed in the PDF (memory/time-heavy), which on a shared host with a tighter budget
/// than a dev machine can plausibly exceed a limit and fail — consistent with the export only
/// failing after deploy, never locally.
///
/// Each thumbnail is generated once (capped at 1600px on the longest edge, JPEG quality 82 — more
/// than enough for both an on-screen card and an A4-page photo slot at print resolution) and
/// cached to disk next to the original, under a "thumbs" subfolder, so a repeat view costs nothing
/// beyond a static file read. The original file is never modified or deleted — the report's "open
/// full size" links still point at it.
///
/// Deliberately does NOT touch upload-time storage (LocalFileStorageService) — that would shrink
/// every future upload too (tickets' evidence/resolution photos included, not just audit reports),
/// which is a reasonable follow-up but a separate, broader decision than fixing these two reports.
/// </summary>
public interface IReportImageService
{
    Task<ReportThumbnail> GetThumbnailAsync(string originalUrl, bool includeBytes, CancellationToken cancellationToken = default);
}

public class ReportImageService : IReportImageService
{
    private const int MaxDimension = 1600;
    private const int JpegQuality = 82;

    private readonly IWebHostEnvironment _env;
    private readonly ILogger<ReportImageService> _logger;

    public ReportImageService(IWebHostEnvironment env, ILogger<ReportImageService> logger)
    {
        _env = env;
        _logger = logger;
    }

    public async Task<ReportThumbnail> GetThumbnailAsync(string originalUrl, bool includeBytes, CancellationToken cancellationToken = default)
    {
        var originalPath = ResolveSafePath(originalUrl);
        var thumbUrl = BuildThumbnailUrl(originalUrl);
        var thumbPath = originalPath is null ? null : ResolveSafePath(thumbUrl);

        if (originalPath is null || thumbPath is null)
            return new ReportThumbnail(originalUrl, null);

        try
        {
            if (!File.Exists(thumbPath))
                await CreateThumbnailAsync(originalPath, thumbPath, cancellationToken);

            byte[]? bytes = includeBytes ? await File.ReadAllBytesAsync(thumbPath, cancellationToken) : null;
            return new ReportThumbnail(thumbUrl, bytes);
        }
        catch (Exception ex)
        {
            // مش صورة قابلة للفك (ملف تالف/امتداد غير مدعوم) أو مشكلة IO — نرجع الأصل بدل ما نكسر
            // التقرير كله؛ نفس فلسفة الـ fallback اللي كانت في AuditPdfData.LoadImage قبل كده.
            _logger.LogWarning(ex, "Report thumbnail generation failed for {Url}, falling back to the original file", originalUrl);
            byte[]? bytes = null;
            if (includeBytes)
            {
                try { bytes = await File.ReadAllBytesAsync(originalPath, cancellationToken); }
                catch (Exception readEx) { _logger.LogWarning(readEx, "Could not read original file either for {Url}", originalUrl); }
            }
            return new ReportThumbnail(originalUrl, bytes);
        }
    }

    private static async Task CreateThumbnailAsync(string originalPath, string thumbPath, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(thumbPath)!);

        using var image = await Image.LoadAsync(originalPath, cancellationToken);
        if (image.Width > MaxDimension || image.Height > MaxDimension)
        {
            image.Mutate(x => x.Resize(new ResizeOptions
            {
                Mode = ResizeMode.Max,
                Size = new Size(MaxDimension, MaxDimension)
            }));
        }

        // بنكتب لملف مؤقت وبعدين بننقله (File.Move ذرّي على نفس الـ volume) — عشان لو طلبين وصلوا في
        // نفس اللحظة (سباق) محدش يقرا ملف نص مكتوب.
        var tempPath = $"{thumbPath}.{Guid.NewGuid():N}.tmp";
        await image.SaveAsJpegAsync(tempPath, new JpegEncoder { Quality = JpegQuality }, cancellationToken);
        File.Move(tempPath, thumbPath, overwrite: true);
    }

    private static string BuildThumbnailUrl(string originalUrl)
    {
        var normalized = originalUrl.Replace('\\', '/').TrimStart('/');
        var dir = Path.GetDirectoryName(normalized)?.Replace('\\', '/') ?? "";
        var name = Path.GetFileNameWithoutExtension(normalized);
        var thumbDir = string.IsNullOrEmpty(dir) ? "thumbs" : $"{dir}/thumbs";
        return $"/{thumbDir}/{name}.jpg";
    }

    /// <summary>Same path-traversal guard AuditPdfData.LoadImage used to apply, now shared.</summary>
    private string? ResolveSafePath(string webPath)
    {
        if (string.IsNullOrWhiteSpace(_env.WebRootPath)) return null;
        var root = Path.GetFullPath(_env.WebRootPath);
        var full = Path.GetFullPath(Path.Combine(root, webPath.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
