using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// A department/team a ticket can be routed to (e.g. "الصيانة", "التشغيل") — added 2026-09-16 so
/// a manually-created ticket can be handed to a team instead of only ever being implicitly
/// worked by the ticket's own branch manager. Departments are a small admin-managed list (see
/// DepartmentsController), same pattern as TicketType.
///
/// Each department has at most one manager, expressed the same way a Branch's manager is —
/// not a FK on this entity, but ApplicationUser.ManagedDepartmentId pointing back at it (mirrors
/// ApplicationUser.ManagedBranchId). Only that person may resolve a ticket assigned to this
/// department (see TicketsController.Resolve) — any BranchManager with branch access can still
/// resolve a ticket that has no department assigned, same as before this feature existed.
///
/// Employees can also just be a *member* of a department without managing it
/// (ApplicationUser.DepartmentId) — informational today (shown on the Employees admin list),
/// not itself a source of any permission.
/// </summary>
public class Department : BaseEntity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>2026-09-27: optional English name (falls back to Name) — see Branch.NameEn.</summary>
    public string? NameEn { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 2026-10-06 (maintenance phase 1): a ticket routed to a department with this flag gets a
    /// WorkOrder (stage 1) and leaves the old «حل التذكرة» flow. Set for «الصيانة» by the
    /// AddMaintenanceFoundation migration (by name, only if it exists — a one-time convenience).
    /// 2026-10-07: edited on the Departments screen («دور القسم في النظام»); at most one department.
    /// </summary>
    public bool IsMaintenance { get; set; }

    /// <summary>2026-10-07: the operations department — BranchManager/OperationsManager members (RoleDepartmentMapping). At most one.</summary>
    public bool IsOperations { get; set; }

    /// <summary>2026-10-07: the quality department — Supervisor/QualityManager members (RoleDepartmentMapping). At most one.</summary>
    public bool IsQuality { get; set; }

    /// <summary>2026-10-07: the three flags above as one value (a department carries at most one of them). Not mapped.</summary>
    public DepartmentSystemRole SystemRole
    {
        get => IsMaintenance ? DepartmentSystemRole.Maintenance
            : IsOperations ? DepartmentSystemRole.Operations
            : IsQuality ? DepartmentSystemRole.Quality
            : DepartmentSystemRole.None;
        set
        {
            IsMaintenance = value == DepartmentSystemRole.Maintenance;
            IsOperations = value == DepartmentSystemRole.Operations;
            IsQuality = value == DepartmentSystemRole.Quality;
        }
    }
}
