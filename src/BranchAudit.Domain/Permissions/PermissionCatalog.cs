using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Permissions;

/// <summary>2026-10-09: the five areas the permission matrix groups its rows by.</summary>
public enum PermissionGroup
{
    Visits = 0,
    Tickets = 1,
    Maintenance = 2,
    Assessments = 3,
    Administration = 4,
    /// <summary>2026-10-13: «معايرة القهوة».</summary>
    Coffee = 5
}

/// <param name="Key">= the named policy it backs (same name as WebApi.Authorization.Policies).</param>
/// <param name="DefaultRoles">Today's role list for that policy (after phase 0). Used for exactly three
/// things: seeding the 7 default positions' grants, the safety net for a user with no position, and the
/// old-vs-new parity check. Never read for a user who has a position.</param>
/// <param name="Kind">2026-10-12: Scope = the stored scope is read somewhere (OrgScopeService / BranchAccessService
/// BranchDataKeys / the hierarchy resolver); Flag = a plain on/off key, always stored as Scope = All.</param>
/// <param name="HintAr">What the scope means FOR THIS KEY (or that it has none) — shown under the matrix row;
/// English in SharedResource.en.resx.</param>
public sealed record PermissionDefinition(string Key, string LabelAr, string LabelEn, PermissionGroup Group, UserRole[] DefaultRoles,
    PermissionKind Kind, string HintAr)
{
    public bool IsFlag => Kind == PermissionKind.Flag;
}

/// <summary>2026-10-12: the two kinds of permission the matrix draws differently.</summary>
public enum PermissionKind
{
    /// <summary>«بنطاق» — — / خاص / قسمه / فروعه / الكل.</summary>
    Scope = 0,

    /// <summary>«تشغيل/إيقاف» — has it or not; stored as Scope = All. Never put a Flag key in
    /// BranchAccessService.BranchDataKeys or pass it to a scope/hierarchy lookup (All would widen access).</summary>
    Flag = 1
}

/// <summary>
/// 2026-10-09 (positions plan, phase 1): THE fixed permission catalog. One key per named policy, each
/// guarding real code (the policy of the same name). What is dynamic is which positions hold which key
/// (PositionPermission, edited in the matrix in phase 3).
///
/// NOT in the catalog — fixed in code, SystemAdmin only, never grantable (decision 6): ManageBranches,
/// ManageEmployees, ManageSupervisors, ManageDepartments, ManageTicketTypes (and, from phase 3, positions,
/// the matrix and the hierarchy). Those policies stay RequireRole(SystemAdmin).
/// </summary>
public static class PermissionCatalog
{
    // ── الزيارات والتدقيق ──
    public const string SubmitVisits = nameof(SubmitVisits);
    public const string ViewOwnDashboard = nameof(ViewOwnDashboard);
    public const string ViewAnyVisit = nameof(ViewAnyVisit);
    public const string ManageVisits = nameof(ManageVisits);
    public const string ManageTemplates = nameof(ManageTemplates);
    public const string ToggleAuditRevisit = nameof(ToggleAuditRevisit);
    public const string RevisitAnyVisit = nameof(RevisitAnyVisit);
    public const string DecideVisitGroups = nameof(DecideVisitGroups);

    // ── التذاكر ──
    public const string ViewTickets = nameof(ViewTickets);
    public const string CreateTickets = nameof(CreateTickets);
    public const string ResolveTickets = nameof(ResolveTickets);
    public const string ValidateTickets = nameof(ValidateTickets);

    // ── الصيانة ──
    public const string ViewMaintenance = nameof(ViewMaintenance);
    public const string ManageWorkOrders = nameof(ManageWorkOrders);
    public const string ApproveMaintenanceSpend = nameof(ApproveMaintenanceSpend);
    public const string ManageMaintenanceFinance = nameof(ManageMaintenanceFinance);
    public const string ConfirmMaintenanceWork = nameof(ConfirmMaintenanceWork);
    public const string BackfillWorkOrders = nameof(BackfillWorkOrders);

    // ── التقييمات ──
    public const string ManageAssessments = nameof(ManageAssessments);
    public const string TakeAssessments = nameof(TakeAssessments);

    // ── الإدارة ──
    public const string ViewDashboard = nameof(ViewDashboard);
    public const string ViewExecutiveDashboard = nameof(ViewExecutiveDashboard);
    public const string ViewAdminHub = nameof(ViewAdminHub);
    public const string ManageCompanySettings = nameof(ManageCompanySettings);

    // 2026-10-09 (phase 2): three keys that replace "is this user role X" checks with no matching policy —
    // each guards real code (the branch-manager home + its branch-manager rules; the QM dashboard; the Ops home).
    public const string ViewBranchHome = nameof(ViewBranchHome);
    public const string ViewQualityDashboard = nameof(ViewQualityDashboard);
    public const string ViewOperationsDashboard = nameof(ViewOperationsDashboard);

    // ── معايرة القهوة (2026-10-13) ──
    public const string ViewCalibrations = nameof(ViewCalibrations);
    public const string SubmitCalibrations = nameof(SubmitCalibrations);
    public const string ManageCoffeeRecipes = nameof(ManageCoffeeRecipes);

    private static readonly UserRole QM = UserRole.QualityManager;
    private static readonly UserRole Ops = UserRole.OperationsManager;
    private static readonly UserRole BM = UserRole.BranchManager;
    private static readonly UserRole Sup = UserRole.Supervisor;
    private static readonly UserRole MM = UserRole.MaintenanceManager;
    private static readonly UserRole Ceo = UserRole.CEO;
    private static readonly UserRole Admin = UserRole.SystemAdmin;

    /// <summary>Every key, in matrix order (group, then this order). DefaultRoles = Program.cs after phase 0.</summary>
    public static readonly IReadOnlyList<PermissionDefinition> All = new PermissionDefinition[]
    {
        new(SubmitVisits, "تنفيذ الزيارات وتقديم التدقيق", "Carry out visits and submit audits", PermissionGroup.Visits, new[] { Sup }, PermissionKind.Scope, "النطاق = أنهي زيارات يقدر يفتحها ويملأها"),
        new(ViewOwnDashboard, "لوحة المشرف الشخصية", "Supervisor's own dashboard", PermissionGroup.Visits, new[] { Sup }, PermissionKind.Flag, "صفحة شخصية — مالهاش نطاق"),
        new(ViewAnyVisit, "عرض كل تقارير الزيارات", "View every visit report", PermissionGroup.Visits, new[] { QM, Ops }, PermissionKind.Scope, "النطاق = أنهي تقارير زيارات يشوفها"),
        new(ManageVisits, "جدولة الزيارات وإدارتها", "Schedule and manage visits", PermissionGroup.Visits, new[] { QM, Ops }, PermissionKind.Scope, "النطاق = يجدول زيارات لأنهي فروع"),
        new(ManageTemplates, "إدارة القوالب والأسئلة", "Manage templates and questions", PermissionGroup.Visits, new[] { QM, Ops, Admin }, PermissionKind.Flag, "القوالب واحدة للشركة كلها — مالهاش نطاق"),
        new(ToggleAuditRevisit, "تشغيل/إيقاف «إعادة الزيارة»", "Switch “Revisit” on/off", PermissionGroup.Visits, new[] { QM, Admin }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(RevisitAnyVisit, "إعادة زيارة أي مشرف", "Revisit any supervisor's visit", PermissionGroup.Visits, new[] { QM }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(DecideVisitGroups, "قرارات الزيارة المجمّعة (إقفال/تأجيل)", "Group-visit decisions (close/reschedule)", PermissionGroup.Visits, new[] { QM }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),

        new(ViewTickets, "عرض التذاكر", "View tickets", PermissionGroup.Tickets, new[] { BM, Ceo, QM, Ops }, PermissionKind.Scope, "النطاق = أنهي تذاكر يشوفها"),
        new(CreateTickets, "فتح تذكرة يدويًا", "Open a ticket manually", PermissionGroup.Tickets, new[] { BM, QM, Ops }, PermissionKind.Scope, "النطاق = يفتح تذاكر لأنهي فروع"),
        new(ResolveTickets, "حل التذاكر (كمسؤول عنها)", "Resolve tickets (as their handler)", PermissionGroup.Tickets, new[] { BM, Sup, QM, Ops }, PermissionKind.Scope, "النطاق = أنهي تذاكر يقدر يحلها"),
        new(ValidateTickets, "اعتماد / إعادة فتح التذاكر", "Approve / reopen tickets", PermissionGroup.Tickets, new[] { QM, Ops }, PermissionKind.Scope, "النطاق = يعتمد تذاكر أنهي فروع"),

        new(ViewMaintenance, "عرض شاشات الصيانة", "View maintenance screens", PermissionGroup.Maintenance, new[] { MM, Ops, QM, Ceo }, PermissionKind.Scope, "النطاق = صيانة أنهي فروع يشوفها"),
        new(ManageWorkOrders, "إدارة أوامر العمل والأصول والموردين", "Manage work orders, assets and suppliers", PermissionGroup.Maintenance, new[] { MM }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(ApproveMaintenanceSpend, "اعتماد عروض الأسعار والفواتير", "Approve quotations and invoices", PermissionGroup.Maintenance, new[] { Ops, QM }, PermissionKind.Scope, "النطاق = مصروفات أنهي فروع يعتمدها"),
        new(ManageMaintenanceFinance, "الدفع والميزانية وإعدادات الصيانة", "Payments, budget and maintenance settings", PermissionGroup.Maintenance, new[] { Ops }, PermissionKind.Flag, "مالية الشركة — مالهاش نطاق"),
        new(ConfirmMaintenanceWork, "تأكيد استلام أعمال الصيانة بالفرع", "Confirm maintenance work at the branch", PermissionGroup.Maintenance, new[] { BM }, PermissionKind.Scope, "النطاق = يأكد استلام الصيانة في أنهي فروع"),
        new(BackfillWorkOrders, "إنشاء أوامر العمل الناقصة", "Create missing work orders", PermissionGroup.Maintenance, new[] { QM, Ops }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),

        new(ManageAssessments, "إدارة التقييمات والنتائج", "Manage assessments and results", PermissionGroup.Assessments, new[] { QM, Ops }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(TakeAssessments, "أداء التقييمات المسندة", "Take assigned assessments", PermissionGroup.Assessments, new[] { BM }, PermissionKind.Flag, "صفحة شخصية — مالهاش نطاق"),

        new(ViewDashboard, "لوحة المؤشرات والفواتير", "KPI dashboard and invoices", PermissionGroup.Administration, new[] { QM, Ops }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(ViewExecutiveDashboard, "اللوحة التنفيذية ومراقبة الفروع", "Executive dashboard and branch monitor", PermissionGroup.Administration, new[] { QM, Ops, Ceo }, PermissionKind.Scope, "النطاق = أنهي فروع تظهر في اللوحة"),
        new(ViewAdminHub, "لوحة الإدارة (الإعدادات)", "Admin hub (settings)", PermissionGroup.Administration, new[] { QM, Ops, Admin }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(ManageCompanySettings, "شعار الشركة والعلامة المائية", "Company logo and watermark", PermissionGroup.Administration, new[] { QM }, PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(ViewBranchHome, "لوحة مدير الفرع (مسؤول عن فرع)", "Branch manager home (responsible for a branch)", PermissionGroup.Administration, new[] { BM }, PermissionKind.Scope, "النطاق = أنهي فروع تظهر في لوحته (عادةً «فروعه»)"),
        new(ViewQualityDashboard, "لوحة الجودة", "Quality dashboard", PermissionGroup.Administration, new[] { QM }, PermissionKind.Flag, "صفحة شخصية — مالهاش نطاق"),
        new(ViewOperationsDashboard, "لوحة التشغيل", "Operations home", PermissionGroup.Administration, new[] { Ops }, PermissionKind.Flag, "صفحة شخصية — مالهاش نطاق"),

        // 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1.
        new(ViewCalibrations, "عرض معايرة القهوة", "View coffee calibrations", PermissionGroup.Coffee, new[] { BM, QM }, PermissionKind.Scope, "النطاق = معايرة أنهي فروع يشوفها"),
        new(SubmitCalibrations, "تسجيل معايرة القهوة", "Log coffee calibrations", PermissionGroup.Coffee, new[] { BM }, PermissionKind.Scope, "النطاق = يسجّل معايرة لأنهي فروع"),
        new(ManageCoffeeRecipes, "إدارة الوصفات القياسية", "Manage standard coffee recipes", PermissionGroup.Coffee, new[] { QM }, PermissionKind.Flag, "الوصفات واحدة للشركة كلها — مالهاش نطاق"),
    };

    private static readonly Dictionary<string, PermissionDefinition> ByKey = All.ToDictionary(d => d.Key);

    public static PermissionDefinition? Find(string key) => ByKey.GetValueOrDefault(key);

    public static bool IsKey(string key) => ByKey.ContainsKey(key);

    public static string GroupLabelAr(PermissionGroup group) => group switch
    {
        PermissionGroup.Visits => "الزيارات والتدقيق",
        PermissionGroup.Tickets => "التذاكر",
        PermissionGroup.Maintenance => "الصيانة",
        PermissionGroup.Assessments => "التقييمات",
        PermissionGroup.Coffee => "معايرة القهوة",
        _ => "الإدارة"
    };

    /// <summary>
    /// The scope seeded for a default grant — a description of TODAY's behaviour (stored only in phase 1,
    /// enforced in phase 4): a supervisor works on their own visits; a branch manager on their branch; the
    /// maintenance manager on its department's work orders; ResolveTickets is always "as the department /
    /// branch handler"; the company-wide roles see everything. 2026-10-12: a Flag key is always All.
    /// </summary>
    public static PermissionScope DefaultScope(string key, UserRole role) => Find(key)?.IsFlag == true ? PermissionScope.All : role switch
    {
        UserRole.Supervisor => key == ResolveTickets ? PermissionScope.Department : PermissionScope.Own,
        UserRole.BranchManager => key == TakeAssessments ? PermissionScope.Own : PermissionScope.Branches,
        UserRole.MaintenanceManager => PermissionScope.Department,
        _ => key == ResolveTickets ? PermissionScope.Department : PermissionScope.All
    };
}
