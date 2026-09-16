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
}
