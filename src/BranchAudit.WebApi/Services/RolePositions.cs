using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-09 (positions plan, phase 1): role → its seeded position (Position.LegacyRole — never by name).
/// Used while employees are still created by picking a role (EmployeesController.Create/Update) and by
/// DbSeeder's backfill. Null when the default positions are not seeded yet — the user then keeps working
/// through the old role rule (PermissionAuthorizationHandler's safety net).
/// </summary>
public static class RolePositions
{
    public static Task<int?> ForRoleAsync(IApplicationDbContext context, UserRole role) =>
        context.Positions
            .Where(p => p.LegacyRole == role && p.IsActive)
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync();
}

/// <summary>
/// 2026-10-09 (positions plan, phase 2): "department = the position's department". The department an employee
/// gets = their position's DepartmentId; only while the role has no seeded position (seed not run) does the old
/// flag mapping (RoleDepartmentMapping) decide. <see cref="Missing"/> = a department was expected but none found.
/// </summary>
public readonly record struct PositionPlacement(int? PositionId, int? DepartmentId, bool Missing, Domain.Enums.DepartmentSystemRole ExpectedSystemRole);

public static class PositionPlacements
{
    public static async Task<PositionPlacement> ForRoleAsync(IApplicationDbContext context, UserRole role)
    {
        var position = await context.Positions
            .Where(p => p.LegacyRole == role && p.IsActive)
            .Select(p => new { p.Id, p.DepartmentId })
            .FirstOrDefaultAsync();
        var expected = RoleDepartmentMapping.SystemRoleFor(role);
        if (position is not null)
            return new PositionPlacement(position.Id, position.DepartmentId,
                position.DepartmentId is null && expected != Domain.Enums.DepartmentSystemRole.None, expected);

        var legacy = await RoleDepartmentMapping.ResolveAsync(context, role);
        return new PositionPlacement(null, legacy.DepartmentId, legacy.Missing, expected);
    }
}
