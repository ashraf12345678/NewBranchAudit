using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Localization;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Processing;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-12 (Trello board): task attachments — the card's «المرفقات» and files sent with a comment.
///   Allowed: jpg/jpeg/png/webp/heic (images), pdf, docx, xlsx. Max 10 MB each, max 10 per upload.
///   Checked on the server three ways: extension, the browser's content type, and the file's own signature
///   (magic bytes / ImageSharp can decode it). jpg/png/webp are re-encoded with ImageSharp (max 2000 px, metadata
///   dropped); HEIC is stored as is (ImageSharp can't decode it — it downloads instead of opening in the lightbox).
///   Files go to private storage (App_Data, IFileStorageService.SavePrivateAsync) — only TasksController serves them.
/// </summary>
public interface ITaskAttachmentService
{
    /// <summary>Null when every file is acceptable, else one line per rejected file.</summary>
    Task<string?> ValidateAsync(IReadOnlyList<IFormFile> files);

    /// <summary>Stores the files (already validated) and adds their rows to the context — the caller saves.</summary>
    Task<List<TaskAttachment>> StoreAsync(IReadOnlyList<IFormFile> files, Guid batchId, int? commentId, string userId, CancellationToken ct);

    static string KindOf(string fileName) => Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant() switch
    {
        "JPEG" => "JPG",
        var k => k
    };

    static string SizeText(long bytes) => bytes >= 1024 * 1024
        ? UiText.T("{0} م.ب", (bytes / 1024d / 1024d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))
        : UiText.T("{0} ك.ب", Math.Max(1, bytes / 1024));
}

public class TaskAttachmentService : ITaskAttachmentService
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const int MaxFiles = 10;
    private const int MaxImageDimension = 2000;
    private const string Folder = "task-attachments";

    private static readonly Dictionary<string, string[]> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = new[] { "image/jpeg", "image/pjpeg" },
        [".jpeg"] = new[] { "image/jpeg", "image/pjpeg" },
        [".png"] = new[] { "image/png" },
        [".webp"] = new[] { "image/webp" },
        // Several browsers (Chrome on Windows) send HEIC with no type or a generic one — the signature decides.
        [".heic"] = new[] { "image/heic", "image/heif", "application/octet-stream", "" },
        [".pdf"] = new[] { "application/pdf" },
        [".docx"] = new[] { "application/vnd.openxmlformats-officedocument.wordprocessingml.document" },
        [".xlsx"] = new[] { "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" }
    };

    private readonly IFileStorageService _storage;

    public TaskAttachmentService(IFileStorageService storage) => _storage = storage;

    public async Task<string?> ValidateAsync(IReadOnlyList<IFormFile> files)
    {
        if (files.Count == 0)
            return UiText.T("اختار ملف الأول.");
        if (files.Count > MaxFiles)
            return UiText.T("أقصى عدد {0} ملفات في المرة.", MaxFiles);

        var errors = new List<string>();
        foreach (var file in files)
        {
            var ext = Path.GetExtension(file.FileName);
            if (!AllowedTypes.TryGetValue(ext, out var types)
                || !types.Contains(file.ContentType ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                errors.Add(UiText.T("«{0}»: نوع الملف مش مسموح (صور، PDF، Word، Excel بس).", file.FileName));
            else if (file.Length == 0)
                errors.Add(UiText.T("«{0}»: الملف فاضي.", file.FileName));
            else if (file.Length > MaxBytes)
                errors.Add(UiText.T("«{0}»: أكبر من 10 م.ب.", file.FileName));
            else if (!await SignatureMatchesAsync(file, ext.ToLowerInvariant()))
                errors.Add(UiText.T("«{0}»: محتوى الملف مش مطابق لنوعه.", file.FileName));
        }
        return errors.Count == 0 ? null : string.Join("\n", errors);
    }

    public async Task<List<TaskAttachment>> StoreAsync(IReadOnlyList<IFormFile> files, Guid batchId, int? commentId, string userId, CancellationToken ct)
    {
        var rows = new List<TaskAttachment>();
        foreach (var file in files)
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            var name = Path.GetFileName(file.FileName);
            if (name.Length > 255) name = name[^255..];
            string key, contentType;
            long size;

            if (ext is ".jpg" or ".jpeg" or ".png" or ".webp")
            {
                // Re-encode: strips metadata (GPS) and anything hidden after the image data, and caps the size.
                await using var input = file.OpenReadStream();
                using var image = await Image.LoadAsync(input, ct);
                image.Metadata.ExifProfile = null;
                if (image.Width > MaxImageDimension || image.Height > MaxImageDimension)
                    image.Mutate(x => x.Resize(new ResizeOptions { Mode = ResizeMode.Max, Size = new Size(MaxImageDimension, MaxImageDimension) }));

                using var output = new MemoryStream();
                if (ext == ".png")
                {
                    await image.SaveAsPngAsync(output, new PngEncoder(), ct);
                    contentType = "image/png";
                }
                else
                {
                    await image.SaveAsJpegAsync(output, new JpegEncoder { Quality = 85 }, ct);
                    contentType = "image/jpeg";
                    name = Path.ChangeExtension(name, ".jpg");
                }
                size = output.Length;
                output.Position = 0;
                key = await _storage.SavePrivateAsync(output, name, Folder, ct);
            }
            else
            {
                contentType = ext switch
                {
                    ".heic" => "image/heic",
                    ".pdf" => "application/pdf",
                    ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                    _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                };
                size = file.Length;
                await using var input = file.OpenReadStream();
                key = await _storage.SavePrivateAsync(input, name, Folder, ct);
            }

            rows.Add(new TaskAttachment
            {
                BatchId = batchId,
                CommentId = commentId,
                FilePath = key,
                FileName = name,
                ContentType = contentType,
                SizeBytes = size,
                UploadedByUserId = userId,
                CreatedBy = userId
            });
        }
        return rows;
    }

    private static async Task<bool> SignatureMatchesAsync(IFormFile file, string ext)
    {
        try
        {
            if (ext is ".jpg" or ".jpeg" or ".png" or ".webp")
            {
                await using var s = file.OpenReadStream();
                var info = await Image.IdentifyAsync(s);
                var format = info.Metadata.DecodedImageFormat?.Name?.ToUpperInvariant();
                return ext switch
                {
                    ".png" => format == "PNG",
                    ".webp" => format == "WEBP",
                    _ => format == "JPEG"
                };
            }

            var head = new byte[12];
            await using (var s = file.OpenReadStream())
            {
                var read = await s.ReadAsync(head);
                if (read < 4) return false;
            }
            return ext switch
            {
                ".pdf" => head[0] == '%' && head[1] == 'P' && head[2] == 'D' && head[3] == 'F',
                ".docx" or ".xlsx" => head[0] == 'P' && head[1] == 'K' && head[2] == 3 && head[3] == 4,
                // ISO-BMFF "ftyp" box with a HEIF brand.
                ".heic" => head[4] == 'f' && head[5] == 't' && head[6] == 'y' && head[7] == 'p'
                           && System.Text.Encoding.ASCII.GetString(head, 8, 4) is "heic" or "heix" or "hevc" or "heim" or "heis" or "mif1" or "msf1",
                _ => false
            };
        }
        catch (Exception)
        {
            return false;
        }
    }
}
