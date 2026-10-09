using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): append-only record of every spend step — quotation nominated,
/// approved, rejected (invoices from phase 2). Amount is a snapshot of the total at that moment.
/// </summary>
public class MaintenanceApprovalLog
{
    public int Id { get; set; }

    public MaintenanceApprovalEntity EntityType { get; set; } = MaintenanceApprovalEntity.Quotation;
    public int EntityId { get; set; }
    public int? WorkOrderId { get; set; }

    public MaintenanceApprovalAction Action { get; set; } = MaintenanceApprovalAction.Nominated;
    public decimal Amount { get; set; }
    public string? Reason { get; set; }

    public string ActorUserId { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public DateTime At { get; set; } = DateTime.UtcNow;
}
