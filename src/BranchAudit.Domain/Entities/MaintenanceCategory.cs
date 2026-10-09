using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): what kind of maintenance work this is (تبريد، كهرباء، سباكة…).
/// Separate from TicketType (the quality taxonomy). Seeded by the AddMaintenanceFoundation migration;
/// no admin screen yet (planned with the maintenance settings, phase 4). Soft delete via IsActive.
/// </summary>
public class MaintenanceCategory : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }

    /// <summary>Lucide icon name shown next to the category.</summary>
    public string? Icon { get; set; }

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
