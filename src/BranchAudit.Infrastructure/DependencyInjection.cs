using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Infrastructure.Files;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.Infrastructure.Persistence;
using BranchAudit.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BranchAudit.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")));

        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ApplicationDbContext>());

        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
            {
                options.Password.RequiredLength = 8;
                options.User.RequireUniqueEmail = true;

                // 2026-10-02: 5 wrong passwords → locked for 15 minutes (AccountController.Login
                // signs in with lockoutOnFailure: true; admins can unlock from Employees/Index).
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders()
            // 2026-10-02: MustChangePassword travels in the cookie as a claim.
            .AddClaimsPrincipalFactory<AppUserClaimsPrincipalFactory>();

        // 2026-10-02: invite / reset links (password-reset tokens) are valid for 3 days. They're also
        // single-use: the token is bound to the security stamp, which changes once the password is set.
        services.Configure<DataProtectionTokenProviderOptions>(options =>
            options.TokenLifespan = TimeSpan.FromDays(3));

        // An admin reset (Employees → «إرسال رابط إعادة تعيين» / «تعيين كلمة سر مؤقتة») changes the
        // security stamp; signed-in sessions notice on the next validation. Default is 30 minutes.
        services.Configure<SecurityStampValidatorOptions>(options =>
            options.ValidationInterval = TimeSpan.FromMinutes(5));

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IFileStorageService, LocalFileStorageService>();
        // 2026-11-22: Inventory — THE only writer of StockBalance (Serializable + UPDLOCK; see IStockLedgerService).
        services.AddScoped<BranchAudit.Application.Inventory.IStockLedgerService, StockLedgerService>();

        return services;
    }
}
