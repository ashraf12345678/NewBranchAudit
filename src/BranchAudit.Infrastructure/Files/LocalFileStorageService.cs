using BranchAudit.Application.Common.Interfaces;
using Microsoft.AspNetCore.Hosting;

namespace BranchAudit.Infrastructure.Files;

public class LocalFileStorageService : IFileStorageService
{
    private readonly IWebHostEnvironment _env;
    private const string UploadsFolder = "uploads/audit-attachments";

    public LocalFileStorageService(IWebHostEnvironment env)
    {
        _env = env;
    }

    public async Task<string> SaveAsync(Stream fileStream, string fileName, string contentType, CancellationToken cancellationToken = default)
    {
        var safeFileName = $"{Guid.NewGuid()}{Path.GetExtension(fileName)}";
        var folderPath = Path.Combine(_env.WebRootPath, UploadsFolder);
        Directory.CreateDirectory(folderPath);

        var fullPath = Path.Combine(folderPath, safeFileName);
        await using var output = File.Create(fullPath);
        await fileStream.CopyToAsync(output, cancellationToken);

        return $"/{UploadsFolder}/{safeFileName}";
    }

    // 2026-10-09: only "/uploads/audit-attachments/<file name>" URLs (what SaveAsync returns) — anything
    // else (other folders, "..", sub-paths) is refused, so a stored URL can never delete outside the folder.
    public Task<bool> DeleteAsync(string fileUrl, CancellationToken cancellationToken = default)
    {
        var prefix = $"/{UploadsFolder}/";
        if (string.IsNullOrEmpty(fileUrl) || !fileUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(false);

        var fileName = fileUrl[prefix.Length..];
        if (fileName.Length == 0 || fileName != Path.GetFileName(fileName) || fileName.Contains(".."))
            return Task.FromResult(false);

        try
        {
            var fullPath = Path.Combine(_env.WebRootPath, UploadsFolder, fileName);
            if (!File.Exists(fullPath))
                return Task.FromResult(false);
            File.Delete(fullPath);
            return Task.FromResult(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(false);
        }
    }

    // 2026-10-12: private files (task attachments) — App_Data is never served as static content.
    private const string PrivateRoot = "App_Data/uploads";

    public async Task<string> SavePrivateAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default)
    {
        if (!IsSafeSegment(folder))
            throw new ArgumentException("Invalid storage folder.", nameof(folder));

        var safeFileName = $"{Guid.NewGuid():N}{Path.GetExtension(fileName).ToLowerInvariant()}";
        var folderPath = Path.Combine(_env.ContentRootPath, PrivateRoot, folder);
        Directory.CreateDirectory(folderPath);

        await using var output = File.Create(Path.Combine(folderPath, safeFileName));
        await fileStream.CopyToAsync(output, cancellationToken);
        return $"{folder}/{safeFileName}";
    }

    public string? GetPrivateFilePath(string key)
    {
        var parts = (key ?? string.Empty).Split('/');
        if (parts.Length != 2 || !IsSafeSegment(parts[0]) || !IsSafeSegment(parts[1]))
            return null;
        var fullPath = Path.Combine(_env.ContentRootPath, PrivateRoot, parts[0], parts[1]);
        return File.Exists(fullPath) ? fullPath : null;
    }

    private static bool IsSafeSegment(string segment) =>
        !string.IsNullOrWhiteSpace(segment) && segment == Path.GetFileName(segment) && !segment.Contains("..");
}
