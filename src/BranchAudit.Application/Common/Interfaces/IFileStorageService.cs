namespace BranchAudit.Application.Common.Interfaces;

public interface IFileStorageService
{
    /// <summary>Saves the file and returns its accessible URL/path.</summary>
    Task<string> SaveAsync(Stream fileStream, string fileName, string contentType, CancellationToken cancellationToken = default);
}
