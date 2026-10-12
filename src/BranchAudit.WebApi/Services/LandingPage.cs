using System.Security.Claims;
using BranchAudit.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// The first screen a user lands on (Login, Home/Start, a notification the user can no longer open).
/// 2026-10-09 (positions plan, phase 2): was RoleLandingPage (by role). Now the FIRST page the user's
/// permissions allow, by this fixed priority — the same screens as before for the 7 seeded positions:
///   ViewOwnDashboard → Dashboard/SupervisorHome (مشرف)
///   ViewBranchHome → Dashboard/BranchHome (مدير فرع)
///   ViewExecutiveDashboard → Dashboard/Index (مدير الجودة / مدير التشغيل / الرئيس التنفيذي — Index picks the variant)
///   ViewMaintenance → MaintenanceHome/Index (مدير الصيانة)
///   ViewAdminHub → Dashboard/Admin (مسؤول النظام)
///   nothing → Home/Index
/// </summary>
public static class LandingPage
{
    private static readonly (string Policy, string Action, string Controller)[] Priority =
    {
        (Policies.ViewOwnDashboard, "SupervisorHome", "Dashboard"),
        (Policies.ViewBranchHome, "BranchHome", "Dashboard"),
        (Policies.ViewExecutiveDashboard, "Index", "Dashboard"),
        (Policies.ViewMaintenance, "Index", "MaintenanceHome"),
        (Policies.ViewAdminHub, "Admin", "Dashboard"),
    };

    public static async Task<(string Action, string Controller)> ForAsync(ClaimsPrincipal user, IAuthorizationService authorization)
    {
        foreach (var (policy, action, controller) in Priority)
            if ((await authorization.AuthorizeAsync(user, policy)).Succeeded)
                return (action, controller);
        return ("Index", "Home");
    }
}
