using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Persistence;

public static class DbSeeder
{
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
        await SyncEmployeeDepartmentsAsync(services, userManager);
    }

    private static async Task SyncEmployeeDepartmentsAsync(IServiceProvider services, UserManager<ApplicationUser> userManager)
    {
        var context = services.GetRequiredService<IApplicationDbContext>();

        foreach (var user in await userManager.Users.ToListAsync())
        {
            var roles = await userManager.GetRolesAsync(user);
            var roleName = roles.FirstOrDefault();
            if (roleName is null || !Enum.TryParse<UserRole>(roleName, out var role))
                continue;

            // 2026-10-07: by the department's flag, never by name, and nothing is created. No flagged
            // department for this role → the user is left as is (not cleared).
            var expected = await RoleDepartmentMapping.ResolveAsync(context, role);
            if (expected.Missing)
                continue;
            if (user.DepartmentId != expected.DepartmentId)
            {
                user.DepartmentId = expected.DepartmentId;
                await userManager.UpdateAsync(user);
            }
        }
    }
}
