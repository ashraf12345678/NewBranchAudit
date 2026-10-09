using BranchAudit.Domain.Enums;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-01: the "first screen" each role lands on — moved here out of AccountController.Login so
/// Login and HomeController.Start (the landing page's "ابدأ الآن" / "دخول المنصة") share one mapping
/// and can't drift apart. Callers pass a role check: <c>roles.Contains</c> after sign-in (the cookie
/// isn't on the request yet), <c>User.IsInRole</c> once the user is already signed in.
/// </summary>
public static class RoleLandingPage
{
    public static (string Action, string Controller) For(Func<string, bool> isInRole)
    {
        // بعد الدمج في كنترولرز حسب المورد (Resource-oriented) بدل الدور (Role-based):
        // كل دور بيهبط على أول شاشة منطقية ليه في الكنترولر المناسب.
        // 2026-09-15، لاحقًا في نفس اليوم: BranchManager بقى بينزل على لوحة تحكم فرعه
        // (Dashboard/BranchHome) بدل قائمة التذاكر مباشرة — التذاكر لسه متاحة من الـ sidebar.
        // 2026-09-16: نفس الفكرة لـ Supervisor — بينزل على لوحة تحكمه (Dashboard/SupervisorHome)
        // بدل ما يروح لفورم "بدء زيارة" على طول؛ "بدء زيارة" لسه متاحة من الـ sidebar.
        if (isInRole(nameof(UserRole.Supervisor)))
            return ("SupervisorHome", "Dashboard");
        if (isInRole(nameof(UserRole.BranchManager)))
            return ("BranchHome", "Dashboard");
        // 2026-09-16: QualityManager/OperationsManager/MaintenanceManager (full admin) and CEO
        // (read-only) all land on the same cross-branch Home page — Dashboard.Index now runs
        // under Policies.ViewExecutiveDashboard, which all four roles satisfy.
        if (isInRole(nameof(UserRole.QualityManager))
            || isInRole(nameof(UserRole.OperationsManager))
            || isInRole(nameof(UserRole.CEO)))
            return ("Index", "Dashboard");
        // 2026-10-06: MaintenanceManager lost ViewExecutiveDashboard (security fix) — lands on the
        // tickets routed to its department until the maintenance home exists.
        if (isInRole(nameof(UserRole.MaintenanceManager)))
            return ("Index", "MaintenanceHome"); // 2026-10-06 (maintenance phase 4): «لوحة الصيانة» (was WorkOrders/Index from phase 1, Tickets/Index before)
        // 2026-09-19: SystemAdmin lands straight on the Admin hub — it's their only real home,
        // since they never get Dashboard/Index (Policies.ViewExecutiveDashboard excludes them).
        if (isInRole(nameof(UserRole.SystemAdmin)))
            return ("Admin", "Dashboard");

        return ("Index", "Home");
    }
}
