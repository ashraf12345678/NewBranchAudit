using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Permissions;

/// <param name="Department">Which flagged department it lives in (Department.IsQuality/IsOperations/
/// IsMaintenance — by flag, never by name); None = company-wide (no department).</param>
/// <param name="ReportsTo">The parent position (by its role); null = top of the tree.</param>
public sealed record DefaultPosition(UserRole Role, string NameAr, string NameEn, DepartmentSystemRole Department,
    bool IsDepartmentManager, UserRole? ReportsTo, int SortOrder);

/// <summary>
/// 2026-10-09 (positions plan, phase 1): the 7 positions seeded to equal today's 7 roles (DbSeeder and
/// sql/SeedDefaultPositions.sql use the same values). Each is tied to its role through Position.LegacyRole.
/// Departments follow RoleDepartmentMapping (by flag). Hierarchy as specified:
///   CEO ← OperationsManager ← QualityManager ← Supervisor; OperationsManager ← BranchManager;
///   OperationsManager ← MaintenanceManager. SystemAdmin is outside the tree (its own root).
/// «مدير القسم» = the role that manages that department's people today: QualityManager (quality),
/// OperationsManager (operations), MaintenanceManager (maintenance).
/// </summary>
public static class DefaultPositions
{
    public static readonly IReadOnlyList<DefaultPosition> All = new DefaultPosition[]
    {
        new(UserRole.CEO, "الرئيس التنفيذي", "Chief Executive Officer", DepartmentSystemRole.None, false, null, 10),
        new(UserRole.OperationsManager, "مدير التشغيل", "Operations Manager", DepartmentSystemRole.Operations, true, UserRole.CEO, 20),
        new(UserRole.QualityManager, "مدير الجودة", "Quality Manager", DepartmentSystemRole.Quality, true, UserRole.OperationsManager, 30),
        new(UserRole.Supervisor, "مشرف", "Supervisor", DepartmentSystemRole.Quality, false, UserRole.QualityManager, 40),
        new(UserRole.BranchManager, "مدير فرع", "Branch Manager", DepartmentSystemRole.Operations, false, UserRole.OperationsManager, 50),
        new(UserRole.MaintenanceManager, "مدير الصيانة", "Maintenance Manager", DepartmentSystemRole.Maintenance, true, UserRole.OperationsManager, 60),
        new(UserRole.SystemAdmin, "مسؤول النظام", "System Administrator", DepartmentSystemRole.None, false, null, 70),
    };

    /// <summary>The seeded grants of a default position = today's role → policy matrix (PermissionCatalog.DefaultRoles).</summary>
    public static IEnumerable<(string Key, PermissionScope Scope)> GrantsFor(UserRole role) =>
        PermissionCatalog.All
            .Where(d => d.DefaultRoles.Contains(role))
            .Select(d => (d.Key, PermissionCatalog.DefaultScope(d.Key, role)));
}
