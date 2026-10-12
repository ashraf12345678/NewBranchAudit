using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// A file attached to a task (batch-level, 2026-10-12) — or to one comment of its conversation (CommentId).
/// Stored privately (never under wwwroot); downloads go through TasksController, which re-checks access.
/// Soft delete (IsActive).
/// </summary>
public class TaskAttachment : BaseEntity
{
    public Guid BatchId { get; set; }
    public int? CommentId { get; set; }

    /// <summary>Storage key returned by IFileStorageService.SavePrivateAsync.</summary>
    public string FilePath { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string UploadedByUserId { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
}
