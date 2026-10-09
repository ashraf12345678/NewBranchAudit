using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): a piece of equipment at one branch (ثلاجة عرض، ماكينة قهوة…).
/// Code is unique: typed by hand, or generated as AS-{Branch.Code}-NNN, falling back to
/// AS-B{BranchId}-NNN when the branch has no code. A work order may point at one asset of its own
/// branch (checked server-side). Soft delete via IsActive.
/// </summary>
public class Asset : BaseEntity
{
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    public int CategoryId { get; set; }
    public MaintenanceCategory Category { get; set; } = null!;

    public int? PurchaseYear { get; set; }
    public AssetStatus Status { get; set; } = AssetStatus.Good;
    public DateOnly? WarrantyUntil { get; set; }

    /// <summary>Replacement cost in the maintenance currency (MaintenanceSettings). Null = unknown.</summary>
    public decimal? ReplacementCost { get; set; }

    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}
