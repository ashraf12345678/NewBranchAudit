using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-09-19: an employee's Department (ApplicationUser.DepartmentId) is now derived entirely
/// from their role, not picked manually — EmployeesController.Create sets it automatically and
/// there is no UI to change it afterward (the old inline "SetDepartment" dropdown was removed
/// outright, same reasoning as SupervisorsController.EditBranches's earlier removal: a control
/// that edits something no longer meaningfully editable would be actively misleading). CEO and
/// SystemAdmin aren't "team" roles, so they get no department (null).
///
/// Shared by EmployeesController.Create/Update, DepartmentsController (re-pointing members when a
/// department's «دور القسم في النظام» is set) and DbSeeder, so the mapping exists exactly once.
///
/// 2026-10-07: no department is found or created by NAME anymore. A role maps to a department
/// system role (DepartmentSystemRole), and the department is the single ACTIVE one carrying that
/// flag (Department.IsMaintenance/IsOperations/IsQuality — set on the Departments screen). Nothing
/// flagged → null, and the caller warns instead of inventing a department.
/// </summary>
public static class RoleDepartmentMapping
{
    public static DepartmentSystemRole SystemRoleFor(UserRole role) => role switch
    {
        UserRole.Supervisor => DepartmentSystemRole.Quality,
        UserRole.QualityManager => DepartmentSystemRole.Quality,
        UserRole.BranchManager => DepartmentSystemRole.Operations,
        UserRole.OperationsManager => DepartmentSystemRole.Operations,
        UserRole.MaintenanceManager => DepartmentSystemRole.Maintenance,
        _ => DepartmentSystemRole.None // CEO, SystemAdmin — no department
    };

    /// <summary>The roles whose members belong to a department with this system role (inverse of SystemRoleFor).</summary>
    public static UserRole[] RolesFor(DepartmentSystemRole systemRole) =>
        Enum.GetValues<UserRole>().Where(r => systemRole != DepartmentSystemRole.None && SystemRoleFor(r) == systemRole).ToArray();

    /// <summary>Departments carrying <paramref name="systemRole"/> (by flag, never by name). None → no rows.</summary>
    public static IQueryable<Department> WithSystemRole(this IQueryable<Department> departments, DepartmentSystemRole systemRole) => systemRole switch
    {
        DepartmentSystemRole.Maintenance => departments.Where(d => d.IsMaintenance),
        DepartmentSystemRole.Operations => departments.Where(d => d.IsOperations),
        DepartmentSystemRole.Quality => departments.Where(d => d.IsQuality),
        _ => departments.Where(d => false)
    };

    /// <summary>Arabic label of a system role (pass it through UiText.T / L[] for display).</summary>
    public static string LabelAr(DepartmentSystemRole systemRole) => systemRole switch
    {
        DepartmentSystemRole.Maintenance => "قسم صيانة",
        DepartmentSystemRole.Operations => "قسم تشغيل",
        DepartmentSystemRole.Quality => "قسم جودة",
        _ => "عادي"
    };

    /// <summary>
    /// The result of resolving a role's department: <see cref="DepartmentId"/> is null either because
    /// the role has no department (CEO/SystemAdmin — <see cref="Missing"/> false) or because no active
    /// department carries the flag (<see cref="Missing"/> true → the caller shows a warning).
    /// </summary>
    public readonly record struct Resolution(int? DepartmentId, DepartmentSystemRole SystemRole)
    {
        public bool Missing => DepartmentId is null && SystemRole != DepartmentSystemRole.None;
    }

    /// <summary>Finds the single active department flagged for this role. Never creates one.</summary>
    public static async Task<Resolution> ResolveAsync(IApplicationDbContext context, UserRole role)
    {
        var systemRole = SystemRoleFor(role);
        if (systemRole == DepartmentSystemRole.None)
            return new Resolution(null, systemRole);

        var id = await context.Departments.WithSystemRole(systemRole)
            .Where(d => d.IsActive)
            .Select(d => (int?)d.Id)
            .FirstOrDefaultAsync();
        return new Resolution(id, systemRole);
    }
}
