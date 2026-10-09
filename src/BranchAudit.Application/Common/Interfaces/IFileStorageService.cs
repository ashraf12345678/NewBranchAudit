namespace BranchAudit.Application.Common.Interfaces;

public interface IFileStorageService
{
    /// <summary>Saves the file and returns its accessible URL/path.</summary>
    Task<string> SaveAsync(Stream fileStream, string fileName, string contentType, CancellationToken cancellationToken = default);

    /// <summary>2026-10-09 (added for the TEMPORARY «إعادة الزيارة»): deletes a file previously returned
    /// by <see cref="SaveAsync"/>. Never throws — false when the URL isn't one of ours, the file is
    /// already gone, or the delete failed (the caller only loses disk space).</summary>
    Task<bool> DeleteAsync(string fileUrl, CancellationToken cancellationToken = default);
}
