namespace BranchAudit.Application.Common.Interfaces;

public interface IFileStorageService
{
    /// <summary>Saves the file and returns its accessible URL/path.</summary>
    Task<string> SaveAsync(Stream fileStream, string fileName, string contentType, CancellationToken cancellationToken = default);

    /// <summary>2026-10-09 (added for the TEMPORARY «إعادة الزيارة»): deletes a file previously returned
    /// by <see cref="SaveAsync"/>. Never throws — false when the URL isn't one of ours, the file is
    /// already gone, or the delete failed (the caller only loses disk space).</summary>
    Task<bool> DeleteAsync(string fileUrl, CancellationToken cancellationToken = default);

    /// <summary>2026-10-12 (task attachments): saves a file OUTSIDE the public web root, under
    /// <c>App_Data/uploads/{folder}</c>, and returns its storage key («{folder}/{random name}{ext}»). Such files
    /// are only ever served by a controller action that re-checks access.</summary>
    Task<string> SavePrivateAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default);

    /// <summary>The full disk path of a key returned by <see cref="SavePrivateAsync"/>, or null when the key
    /// is malformed (other folders, "..") or the file is gone.</summary>
    string? GetPrivateFilePath(string key);
}
