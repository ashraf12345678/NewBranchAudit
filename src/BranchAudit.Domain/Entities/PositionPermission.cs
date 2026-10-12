using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-09 (positions plan, phase 1): one grant — the position holds the catalog key
/// (Domain.Permissions.PermissionCatalog) with a scope. Unique per (PositionId, PermissionKey).
/// </summary>
public class PositionPermission
{
    public int Id { get; set; }

    public int PositionId { get; set; }
    public Position Position { get; set; } = null!;

    /// <summary>A PermissionCatalog key (= the policy name).</summary>
    public string PermissionKey { get; set; } = string.Empty;

    public PermissionScope Scope { get; set; } = PermissionScope.Own;
}
