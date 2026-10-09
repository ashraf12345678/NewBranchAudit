using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): one row per work-order stage change (and per waiting-for-parts
/// toggle, where FromStage = ToStage). Append-only; feeds the details timeline and records which role
/// acted.
/// </summary>
public class WorkOrderStageLog
{
    public int Id { get; set; }

    public int WorkOrderId { get; set; }
    public WorkOrder WorkOrder { get; set; } = null!;

    /// <summary>Null for the creation row.</summary>
    public WorkOrderStage? FromStage { get; set; }
    public WorkOrderStage ToStage { get; set; }

    public string ActorUserId { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
}
