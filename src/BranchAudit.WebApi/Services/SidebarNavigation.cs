using System.Security.Claims;
using BranchAudit.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace BranchAudit.WebApi.Services;

// 2026-10-07: data-driven sidebar. ONE definition (SidebarNavigation.Groups: groups → items) rendered
// by Views/Shared/_SidebarNav.cshtml for every role, instead of one hard-coded block per role in
// _Layout. An item is shown when the user passes its Policy (the same policy the page itself enforces)
// and (2026-10-09) nothing else — the role filter was removed in positions plan phase 2.
// Labels are the Arabic resource keys (localized with L[] in the partial).

/// <summary>Which SidebarData count an item shows as its badge.</summary>
public enum SidebarBadge { None, OpenTickets, MyWork, GradingQueue, MaintenanceApprovals }

/// <summary>Active-match rule: this controller, and (when given) one of these actions. No actions = any action.</summary>
public sealed record NavMatch(string Controller, params string[] Actions);

public sealed record NavItemDef(
    string Key, string Label, string Icon, string Controller, string Action, NavMatch[] Match,
    string? Policy = null, SidebarBadge Badge = SidebarBadge.None, bool SoftBadge = false,
    // 2026-10-13: also requires at least ONE of these policies (null = no extra rule). Permission-based, never a role name.
    string[]? AlsoAnyOf = null);

public sealed record NavGroupDef(string Key, string Label, string Icon, NavItemDef[] Items);

public static class SidebarNavigation
{
    private static NavMatch[] M(params NavMatch[] m) => m;
    private static NavMatch C(string controller, params string[] actions) => new(controller, actions);

    /// <summary>
    /// The whole sidebar, in order. A group whose user sees exactly one item is rendered as that plain
    /// link; a group with none is hidden. «لوحة القيادة» lists each role's home — only one is ever visible.
    /// </summary>
    public static readonly NavGroupDef[] Groups =
    {
        new("dashboard", "لوحة القيادة", "house", new NavItemDef[]
        {
            new("dash-exec", "لوحة القيادة", "house", "Dashboard", "Index", M(C("Dashboard", "Index")), Policies.ViewExecutiveDashboard),
            new("dash-branch", "لوحة القيادة", "house", "Dashboard", "BranchHome", M(C("Dashboard", "BranchHome")), Policies.ViewBranchHome), // 2026-10-09: was ViewTickets + Roles: BranchManager
            new("dash-supervisor", "لوحة القيادة", "house", "Dashboard", "SupervisorHome", M(C("Dashboard", "SupervisorHome")), Policies.ViewOwnDashboard),
        }),
        new("monitor", "مراقبة الفروع", "eye", new NavItemDef[]
        {
            // 2026-10-13: hidden for the executive view (no quality / operations dashboard) — its «خريطة الشبكة» tab replaces
            // it there. The route itself is unchanged and still open to ViewExecutiveDashboard.
            new("branches-overview", "مراقبة الفروع", "eye", "Dashboard", "BranchesOverview", M(C("Dashboard", "BranchesOverview", "Branch")), Policies.ViewExecutiveDashboard,
                AlsoAnyOf: new[] { Policies.ViewQualityDashboard, Policies.ViewOperationsDashboard }),
        }),
        new("visits", "الزيارات", "calendar", new NavItemDef[]
        {
            new("visits", "الزيارات", "calendar", "Visits", "Index", M(C("Visits"), C("VisitGroups")) /* 2026-10-09: + «زيارة مجمّعة» page */, Policies.ManageVisits),
            new("audit-reports", "تقارير التدقيق", "file-text", "Audits", "Index", M(C("Audits", "Index", "Details")), Policies.ViewAnyVisit),
            // Supervisor: the audit starts only from «زياراتي» (an assigned, due visit).
            new("my-visits", "زياراتي", "calendar", "Visits", "Calendar", M(C("Visits", "Calendar", "Details"), C("Audits", "Create")), Policies.SubmitVisits),
            new("my-audits", "تدقيقاتي السابقة", "history", "Audits", "History", M(C("Audits", "History", "Report")), Policies.SubmitVisits),
        }),
        new("assessments", "التقييمات", "graduation-cap", new NavItemDef[]
        {
            new("assessment-bank", "بنك الأسئلة", "library", "AssessmentQuestions", "Index", M(C("AssessmentQuestions")), Policies.ManageAssessments),
            new("assessment-exams", "الامتحانات", "clipboard-list", "Assessments", "Index", M(C("Assessments")), Policies.ManageAssessments),
            new("assessment-results", "النتائج", "chart-bar", "AssessmentResults", "Index", M(C("AssessmentResults")), Policies.ManageAssessments, Badge: SidebarBadge.GradingQueue),
            new("my-assessments", "تقييماتي", "graduation-cap", "MyAssessments", "Index", M(C("MyAssessments")), Policies.TakeAssessments),
        }),
        new("followup", "المتابعة", "list-checks", new NavItemDef[]
        {
            new("tickets", "التذاكر", "ticket", "Tickets", "Index", M(C("Tickets")), Policies.ViewTickets, Badge: SidebarBadge.OpenTickets),
            new("tasks", "المهام", "square-check-big", "Tasks", "Index", M(C("Tasks")), Badge: SidebarBadge.MyWork, SoftBadge: true),
            new("invoices", "الفواتير", "banknote", "Invoices", "Index", M(C("Invoices")), Policies.ViewDashboard),
        }),
        // 2026-10-13: Coffee Calibration — one item (branch page for a branch manager, network page for the QM).
        new("coffee", "معايرة القهوة", "coffee", new NavItemDef[]
        {
            new("calibrations", "معايرة القهوة", "coffee", "Calibrations", "Index", M(C("Calibrations")), Policies.ViewCalibrations),
        }),
        new("maintenance", "الصيانة", "wrench", new NavItemDef[]
        {
            new("mnt-home", "لوحة الصيانة", "layout-grid", "MaintenanceHome", "Index", M(C("MaintenanceHome")), Policies.ViewMaintenance),
            new("mnt-workorders", "أوامر العمل", "wrench", "WorkOrders", "Index", M(C("WorkOrders")), Policies.ViewMaintenance),
            new("mnt-branches", "الفروع والأصول", "building-2", "MaintenanceBranches", "Index", M(C("MaintenanceBranches")), Policies.ViewMaintenance),
            new("mnt-invoices", "فواتير الصيانة", "receipt", "MaintenanceInvoices", "Index", M(C("MaintenanceInvoices")), Policies.ViewMaintenance),
            new("mnt-assets", "الأصول والمعدات", "box", "Assets", "Index", M(C("Assets")), Policies.ManageWorkOrders),
            new("mnt-suppliers", "الموردون والفنيون", "truck", "Suppliers", "Index", M(C("Suppliers")), Policies.ManageWorkOrders),
            new("mnt-approvals", "اعتماد الصيانة", "badge-check", "MaintenanceApprovals", "Index", M(C("MaintenanceApprovals")), Policies.ApproveMaintenanceSpend, Badge: SidebarBadge.MaintenanceApprovals),
            new("mnt-reports", "التقارير", "chart-column", "MaintenanceReports", "Index", M(C("MaintenanceReports")), Policies.ViewMaintenance),
            new("mnt-settings", "إعدادات الصيانة", "sliders-horizontal", "MaintenanceSettings", "Index", M(C("MaintenanceSettings")), Policies.ViewMaintenance),
        }),
        new("admin", "الإدارة", "settings", new NavItemDef[]
        {
            // the hub; CompanySettings has no page of its own (its forms live on the hub)
            new("admin-hub", "الإعدادات", "settings", "Dashboard", "Admin", M(C("Dashboard", "Admin"), C("CompanySettings")), Policies.ViewAdminHub),
            new("admin-branches", "الفروع", "building", "Branches", "Index", M(C("Branches")), Policies.ManageBranches),
            new("admin-employees", "الموظفون", "users", "Employees", "Index", M(C("Employees")), Policies.ManageEmployees),
            new("admin-supervisors", "المشرفون", "user-check", "Supervisors", "Index", M(C("Supervisors")), Policies.ManageSupervisors),
            new("admin-departments", "الأقسام والمسميات", "network", "Departments", "Index", M(C("Departments")), Policies.ManageDepartments),
            // 2026-10-09 (positions plan, phase 3): the permission matrix + the hierarchy (SystemAdmin only).
            new("admin-permissions", "الصلاحيات", "shield-check", "Permissions", "Index", M(C("Permissions")), Policies.ManagePositions),
            new("admin-hierarchy", "الهيكل التنظيمي", "git-fork", "Positions", "Hierarchy", M(C("Positions")), Policies.ManagePositions),
            new("admin-tickettypes", "أنواع التذاكر", "tags", "TicketTypes", "Index", M(C("TicketTypes")), Policies.ManageTicketTypes), // 2026-10-09: SystemAdmin only
            new("admin-coffee-recipes", "الوصفات القياسية", "book-open", "CoffeeRecipes", "Index", M(C("CoffeeRecipes")), Policies.ManageCoffeeRecipes), // 2026-10-13: QualityManager
        }),
        // 2026-10-10: moved out of «الإدارة» into its own group at the very end (one item → renders as a plain link).
        new("templates", "الأسئلة والقوالب", "list-tree", new NavItemDef[]
        {
            new("admin-questions", "الأسئلة والقوالب", "list-tree", "Questions", "Index", M(C("Questions"), C("Templates")), Policies.ManageTemplates),
        }),
    };
}

// ---- Resolved for one request (only what this user may see) ----

public sealed class SidebarNavModel
{
    public List<SidebarNavGroup> Groups { get; } = new();
}

public sealed class SidebarNavGroup
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Icon { get; init; }
    public List<SidebarNavLink> Items { get; } = new();
    public bool Active => Items.Any(i => i.Active);
    public bool IsSingle => Items.Count == 1;

    /// <summary>Shown on the header while the group is collapsed: the sum of the items' badges.</summary>
    public int BadgeSum => Items.Sum(i => i.Badge ?? 0);

    /// <summary>Red when any counted item has a red badge, soft (teal) when they're all soft.</summary>
    public bool BadgeSoft => Items.Where(i => i.Badge > 0).All(i => i.SoftBadge);
}

public sealed class SidebarNavLink
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Icon { get; init; }
    public required string Controller { get; init; }
    public required string Action { get; init; }
    public bool Active { get; init; }
    public int? Badge { get; init; }
    public bool SoftBadge { get; init; }
}

public interface ISidebarNavigationService
{
    Task<SidebarNavModel> BuildAsync(ClaimsPrincipal user, string? controller, string? action, SidebarData? data);
}

public class SidebarNavigationService : ISidebarNavigationService
{
    private readonly IAuthorizationService _authorization;

    public SidebarNavigationService(IAuthorizationService authorization) => _authorization = authorization;

    public async Task<SidebarNavModel> BuildAsync(ClaimsPrincipal user, string? controller, string? action, SidebarData? data)
    {
        var model = new SidebarNavModel();
        var policyCache = new Dictionary<string, bool>();

        foreach (var group in SidebarNavigation.Groups)
        {
            var resolved = new SidebarNavGroup { Key = group.Key, Label = group.Label, Icon = group.Icon };
            foreach (var item in group.Items)
            {
                if (item.Policy is not null)
                {
                    if (!policyCache.TryGetValue(item.Policy, out var allowed))
                        policyCache[item.Policy] = allowed = (await _authorization.AuthorizeAsync(user, item.Policy)).Succeeded;
                    if (!allowed)
                        continue;
                }
                if (item.AlsoAnyOf is { Length: > 0 })
                {
                    var any = false;
                    foreach (var policy in item.AlsoAnyOf)
                    {
                        if (!policyCache.TryGetValue(policy, out var ok))
                            policyCache[policy] = ok = (await _authorization.AuthorizeAsync(user, policy)).Succeeded;
                        if (ok) { any = true; break; }
                    }
                    if (!any)
                        continue;
                }

                resolved.Items.Add(new SidebarNavLink
                {
                    Key = item.Key,
                    Label = item.Label,
                    Icon = item.Icon,
                    Controller = item.Controller,
                    Action = item.Action,
                    Active = item.Match.Any(m => IsMatch(m, controller, action)),
                    Badge = BadgeFor(item.Badge, data),
                    SoftBadge = item.SoftBadge
                });
            }
            if (resolved.Items.Count > 0)
                model.Groups.Add(resolved);
        }
        return model;
    }

    private static bool IsMatch(NavMatch match, string? controller, string? action) =>
        string.Equals(match.Controller, controller, StringComparison.OrdinalIgnoreCase)
        && (match.Actions.Length == 0 || match.Actions.Any(a => string.Equals(a, action, StringComparison.OrdinalIgnoreCase)));

    private static int? BadgeFor(SidebarBadge badge, SidebarData? data) => badge switch
    {
        SidebarBadge.OpenTickets => data?.OpenTickets,
        SidebarBadge.MyWork => data?.MyWork,
        SidebarBadge.GradingQueue => data?.AssessmentGradingQueue,
        SidebarBadge.MaintenanceApprovals => data?.PendingMaintenanceApprovals,
        _ => null
    };
}
