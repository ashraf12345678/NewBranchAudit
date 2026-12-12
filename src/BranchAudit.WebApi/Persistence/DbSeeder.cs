using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Persistence;

public static class DbSeeder
{
    private static readonly string[] PhaseTwoKeys =
    {
        PermissionCatalog.ViewBranchHome, PermissionCatalog.ViewQualityDashboard, PermissionCatalog.ViewOperationsDashboard,
        // 2026-10-13: coffee calibration keys — topped up the same way (sql/AddCoffeeCalibration.sql does the same).
        PermissionCatalog.ViewCalibrations, PermissionCatalog.SubmitCalibrations, PermissionCatalog.ManageCoffeeRecipes,
        // 2026-10-21: sales keys (sql/AddSales.sql does the same).
        PermissionCatalog.ViewSales, PermissionCatalog.EnterSales, PermissionCatalog.ApproveSalesDay, PermissionCatalog.ManageSalesSettings, PermissionCatalog.UnlockSalesDay,
        // 2026-11-22: inventory keys that have a default role (sql/AddInventoryWarehouse.sql does the same, and also creates
        // the «مدير المخزن» position with FulfillStockRequests / ManageWarehouseStock / ManageInventoryItems / ViewWarehouse).
        PermissionCatalog.ViewWarehouse, PermissionCatalog.ManageInventoryItems, PermissionCatalog.CreateStockRequests,
        PermissionCatalog.ConfirmStockReceipt, PermissionCatalog.ViewAllStockRequests,
        // 2026-11-28: inventory phase 2 (sql/AddBranchInventory.sql does the same, plus ManageOpeningBalances on «مدير المخزن»).
        PermissionCatalog.ViewBranchInventory, PermissionCatalog.EnterBranchInventory, PermissionCatalog.UnlockBranchInventoryDay,
        PermissionCatalog.ConfirmStockTransfer, PermissionCatalog.ManageOpeningBalances,
        // 2026-11-28: menu & recipes (sql/AddMenuAndRecipes.sql does the same, plus ViewMenu + ViewMenuCosts on «مدير المخزن»).
        PermissionCatalog.ViewMenu, PermissionCatalog.ViewMenuCosts, PermissionCatalog.ManageProducts, PermissionCatalog.ManageBranchMenu,
        // 2026-12-01: POS (sql/AddPos.sql does the same, plus UsePos on every position holding EnterSales «فروعه» = «كاشير»).
        PermissionCatalog.UsePos, PermissionCatalog.ViewPosOrders, PermissionCatalog.VoidPosOrders, PermissionCatalog.RefundPosOrders, PermissionCatalog.ManagePosSettings
    };

    public static async Task SeedAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var configuration = services.GetRequiredService<IConfiguration>();

        // 1) الأدوار الثلاثة بنفس أسماء الـ Enum عشان [Authorize(Roles = "...")] يشتغل مباشرة
        foreach (var roleName in Enum.GetNames<UserRole>())
        {
            if (!await roleManager.RoleExistsAsync(roleName))
                await roleManager.CreateAsync(new IdentityRole(roleName));
        }

        // 2) أول مستخدم مدير جودة (من appsettings أو قيم افتراضية للتطوير فقط)
        var adminEmail = configuration["Seed:QualityManagerEmail"] ?? "quality.manager@branchaudit.local";
        var adminPassword = configuration["Seed:QualityManagerPassword"] ?? "ChangeMe123!";

        if (await userManager.FindByEmailAsync(adminEmail) is null)
        {
            var admin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                FullName = "Quality Manager",
                EmailConfirmed = true
            };

            var result = await userManager.CreateAsync(admin, adminPassword);
            if (result.Succeeded)
                await userManager.AddToRoleAsync(admin, nameof(UserRole.QualityManager));
        }

        // 3) 2026-09-19: مزامنة القسم (DepartmentId) لكل الموظفين الحاليين مع قاعدة "القسم بيتحدد
        // حسب الدور" (RoleDepartmentMapping) — تصحيح لمرة واحدة لموظفين اتعملوا قبل القاعدة دي.
        // آمن ومتكرر (idempotent): موظف قسمه مظبوط بالفعل هيتخطى من غير UpdateAsync.
        // (2026-10-09: the department sync moved after the positions seed below — department = the position's.)

        // 4) 2026-10-09 (positions plan, phase 1): the 7 default positions + their grants + every user's
        // PositionId — the same logic as sql/SeedDefaultPositions.sql. Idempotent.
        await SeedDefaultPositionsAsync(services, userManager);
        await SyncEmployeeDepartmentsAsync(services, userManager);
    }

    /// <summary>
    /// 2026-10-09: creates the default positions that don't exist yet (matched by Position.LegacyRole, never by
    /// name; department by flag via RoleDepartmentMapping), fills a missing ReportsTo, seeds the grants of a
    /// default position only while it has NONE (so a later matrix edit is never undone), and backfills
    /// PositionId for users that have none (from their role). Same as sql/SeedDefaultPositions.sql.
    /// </summary>
    private static async Task SeedDefaultPositionsAsync(IServiceProvider services, UserManager<ApplicationUser> userManager)
    {
        var context = services.GetRequiredService<IApplicationDbContext>();

        var byRole = (await context.Positions.Include(p => p.Permissions).Where(p => p.LegacyRole != null).ToListAsync())
            .ToDictionary(p => p.LegacyRole!.Value);

        foreach (var d in DefaultPositions.All.Where(d => !byRole.ContainsKey(d.Role)))
        {
            var departmentId = await context.Departments.WithSystemRole(d.Department)
                .Where(x => x.IsActive)
                .OrderBy(x => x.Id)
                .Select(x => (int?)x.Id)
                .FirstOrDefaultAsync();
            var managerTaken = departmentId is not null
                && await context.Positions.AnyAsync(p => p.DepartmentId == departmentId && p.IsDepartmentManager && p.IsActive);
            var position = new Position
            {
                Name = d.NameAr,
                NameEn = d.NameEn,
                DepartmentId = departmentId,
                IsDepartmentManager = d.IsDepartmentManager && departmentId is not null && !managerTaken,
                IsSystem = true,
                IsActive = true,
                SortOrder = d.SortOrder,
                LegacyRole = d.Role
            };
            context.Positions.Add(position);
            byRole[d.Role] = position;
        }
        await context.SaveChangesAsync();

        foreach (var d in DefaultPositions.All)
        {
            var position = byRole[d.Role];
            if (d.ReportsTo is UserRole parent && position.ReportsToPositionId is null)
                position.ReportsToPositionId = byRole[parent].Id;
            if (position.Permissions.Count == 0)
                foreach (var (key, scope) in DefaultPositions.GrantsFor(d.Role))
                    position.Permissions.Add(new PositionPermission { PermissionKey = key, Scope = scope });

            // 2026-10-09 (phase 2): keys added after phase 1 are topped up even on an already-seeded position
            // (same as step 3b of sql/SeedDefaultPositions.sql).
            foreach (var (key, scope) in DefaultPositions.GrantsFor(d.Role).Where(g => PhaseTwoKeys.Contains(g.Key)))
                if (position.Permissions.All(p => p.PermissionKey != key))
                    position.Permissions.Add(new PositionPermission { PermissionKey = key, Scope = scope });
        }
        await context.SaveChangesAsync();

        foreach (var user in await userManager.Users.Where(u => u.PositionId == null).ToListAsync())
        {
            var role = (await userManager.GetRolesAsync(user))
                .Select(r => Enum.TryParse<UserRole>(r, out var parsed) ? parsed : (UserRole?)null)
                .FirstOrDefault(r => r is not null);
            if (role is null || !byRole.TryGetValue(role.Value, out var position))
                continue;
            user.PositionId = position.Id;
            await userManager.UpdateAsync(user);
        }
    }

    /// <summary>
    /// 2026-10-09 (positions plan, phase 2): an employee's department = their position's department. Users with a
    /// position get Position.DepartmentId (null for company-wide positions); users without one keep the old
    /// role → flagged-department rule. Runs AFTER SeedDefaultPositionsAsync. Idempotent.
    /// </summary>
    private static async Task SyncEmployeeDepartmentsAsync(IServiceProvider services, UserManager<ApplicationUser> userManager)
    {
        var context = services.GetRequiredService<IApplicationDbContext>();
        var departmentByPosition = await context.Positions
            .ToDictionaryAsync(p => p.Id, p => p.DepartmentId);

        foreach (var user in await userManager.Users.ToListAsync())
        {
            int? expected;
            if (user.PositionId is int positionId && departmentByPosition.TryGetValue(positionId, out var positionDepartment))
            {
                expected = positionDepartment;
            }
            else
            {
                var roleName = (await userManager.GetRolesAsync(user)).FirstOrDefault();
                if (roleName is null || !Enum.TryParse<UserRole>(roleName, out var role))
                    continue;
                // by the department's flag, never by name, and nothing is created. No flagged department → left as is.
                var legacy = await RoleDepartmentMapping.ResolveAsync(context, role);
                if (legacy.Missing)
                    continue;
                expected = legacy.DepartmentId;
            }

            if (user.DepartmentId != expected)
            {
                user.DepartmentId = expected;
                await userManager.UpdateAsync(user);
            }
        }
    }
}
