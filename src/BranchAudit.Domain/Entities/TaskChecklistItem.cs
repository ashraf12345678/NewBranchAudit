using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// One «قائمة التنفيذ» item of ONE task copy (2026-10-12). When the creator adds an item to a multi-recipient
/// batch it is added to every copy; a recipient's own items stay on their copy. Soft delete (IsActive).
/// </summary>
public class TaskChecklistItem : BaseEntity
{
    public int WorkTaskId { get; set; }
    public WorkTask WorkTask { get; set; } = null!;

    public string Text { get; set; } = string.Empty;
    public bool IsDone { get; set; }
    public DateTime? DoneAt { get; set; }
    public string? DoneByUserId { get; set; }
    public string? AssignedToUserId { get; set; }
    public int Order { get; set; }
    public bool IsActive { get; set; } = true;
    public string CreatedByUserId { get; set; } = string.Empty;
}

