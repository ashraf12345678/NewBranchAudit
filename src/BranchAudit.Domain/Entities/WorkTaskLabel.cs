using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>Labels are batch-level: one row per (BatchId, TaskLabelId), shared by every copy of the task.</summary>
public class WorkTaskLabel : BaseEntity
{
    public Guid BatchId { get; set; }
    public int TaskLabelId { get; set; }
    public TaskLabel TaskLabel { get; set; } = null!;
}

