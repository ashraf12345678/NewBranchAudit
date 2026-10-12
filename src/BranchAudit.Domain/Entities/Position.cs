using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-09 (positions plan, phase 1): «المسمى الوظيفي». Belongs to a department (null = company-wide,
/// e.g. الرئيس التنفيذي, مسؤول النظام). Every employee holds exactly one (ApplicationUser.PositionId —
/// nullable during the transition). What a position may do = its PositionPermission rows. One position per
/// department may be «مدير القسم» (filtered unique index); only one active user may hold it (enforced on the
/// screens in phase 3). Soft delete only (IsActive).
///
/// Phase 1 status: the positions exist and drive every catalog policy (PermissionAuthorizationHandler);
/// the department manager is still ApplicationUser.ManagedDepartmentId until phase 2.
/// </summary>
public class Position : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }

    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }

    /// <summary>«مدير القسم» — the department's manager position (at most one per department).</summary>
    public bool IsDepartmentManager { get; set; }

    /// <summary>The position above this one (a tree, no cycles). Used only for visibility, escalation and
    /// approval routing (phase 4) — never for managing user accounts.</summary>
    public int? ReportsToPositionId { get; set; }
    public Position? ReportsTo { get; set; }

    /// <summary>Seeded by the system (the 7 default positions).</summary>
    public bool IsSystem { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    /// <summary>
    /// Deviation from the plan's field list: the role a SEEDED position stands for (unique, null for every
    /// position created later). Lets phase 1 map role ↔ position without any lookup by name — "Add Employee:
    /// role picked → its seeded position", the backfill, and the parity check. Legacy, like UserRole itself.
    /// </summary>
    public UserRole? LegacyRole { get; set; }

    public ICollection<PositionPermission> Permissions { get; set; } = new List<PositionPermission>();
}
