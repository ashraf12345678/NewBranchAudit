using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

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
    }
}
