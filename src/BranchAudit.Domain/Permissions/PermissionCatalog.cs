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
    Coffee = 5,
    /// <summary>2026-10-21: «المبيعات».</summary>
    Sales = 6,
    /// <summary>2026-11-22: «المخزن».</summary>
    Inventory = 7,
    /// <summary>2026-11-28: «المنيو والوصفات».</summary>
    Menu = 8,
    /// <summary>2026-12-01: «نقطة البيع» (built-in POS, inventory phase 4).</summary>
    Pos = 9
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

    // ── المبيعات (2026-10-21) ──
    public const string ViewSales = nameof(ViewSales);
    public const string EnterSales = nameof(EnterSales);
    public const string ApproveSalesDay = nameof(ApproveSalesDay);
    public const string ManageSalesSettings = nameof(ManageSalesSettings);
    public const string UnlockSalesDay = nameof(UnlockSalesDay);

    // ── المخزن (2026-11-22) ──
    public const string ViewWarehouse = nameof(ViewWarehouse);
    public const string ManageWarehouseStock = nameof(ManageWarehouseStock);
    public const string ManageInventoryItems = nameof(ManageInventoryItems);
    public const string FulfillStockRequests = nameof(FulfillStockRequests);
    public const string CreateStockRequests = nameof(CreateStockRequests);
    public const string ConfirmStockReceipt = nameof(ConfirmStockReceipt);
    public const string ViewAllStockRequests = nameof(ViewAllStockRequests);
    // 2026-11-28: phase 2 — the branch daily inventory sheet, transfers, opening balances, monthly reports.
    public const string ViewBranchInventory = nameof(ViewBranchInventory);
    public const string EnterBranchInventory = nameof(EnterBranchInventory);
    public const string UnlockBranchInventoryDay = nameof(UnlockBranchInventoryDay);
    public const string ConfirmStockTransfer = nameof(ConfirmStockTransfer);
    public const string ManageOpeningBalances = nameof(ManageOpeningBalances);

    // ── المنيو والوصفات (2026-11-28, inventory phase 3) ──
    public const string ViewMenu = nameof(ViewMenu);
    public const string ViewMenuCosts = nameof(ViewMenuCosts);
    public const string ManageProducts = nameof(ManageProducts);
    public const string ManageBranchMenu = nameof(ManageBranchMenu);

    // ── نقطة البيع (2026-12-01, inventory phase 4) ──
    public const string UsePos = nameof(UsePos);
    public const string ViewPosOrders = nameof(ViewPosOrders);
    public const string VoidPosOrders = nameof(VoidPosOrders);
    public const string RefundPosOrders = nameof(RefundPosOrders);
    public const string ManagePosSettings = nameof(ManagePosSettings);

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

        // 2026-10-21: Sales («المبيعات»). SystemAdmin never gets a sales key.
        new(ViewSales, "عرض المبيعات", "View sales", PermissionGroup.Sales, new[] { BM, QM, Ops, Ceo }, PermissionKind.Scope, "النطاق = مبيعات أنهي فروع يشوفها"),
        // 2026-10-24: logged per shift by the cashier (a «كاشير» position created by the SystemAdmin, scope «فروعه») — and, also
        // 2026-10-24 at the owner's request, by the branch manager, who picks a free shift of one of its branches.
        new(EnterSales, "تسجيل مبيعات الشيفت (كاشير / مدير فرع)", "Log shift sales (cashier / branch manager)", PermissionGroup.Sales, new[] { BM }, PermissionKind.Scope, "النطاق = يسجّل شيفتات أنهي فروع"),
        new(ApproveSalesDay, "اعتماد يوم المبيعات / إرجاع شيفت", "Approve a sales day / return a shift", PermissionGroup.Sales, new[] { BM }, PermissionKind.Scope, "النطاق = يعتمد أيام أنهي فروع"),
        new(ManageSalesSettings, "إعدادات المبيعات (التطبيقات والعمولات)", "Sales settings (apps and commissions)", PermissionGroup.Sales, new[] { QM, Ops }, PermissionKind.Flag, "الإعدادات واحدة للشركة كلها — مالهاش نطاق"),
        new(UnlockSalesDay, "فتح يوم مبيعات معتمد للتعديل", "Unlock an approved sales day", PermissionGroup.Sales, new[] { QM }, PermissionKind.Flag, "مفتاح — والفرع لازم يكون في نطاق عرضه"),

        // 2026-11-22: Inventory («المخزن»), phase 1. SystemAdmin never gets an inventory key. The warehouse manager is a
        // POSITION («مدير المخزن», no UserRole — created + granted by the data step of sql/AddInventoryWarehouse.sql), so
        // FulfillStockRequests / ManageWarehouseStock have no default role (the safety net never grants them).
        new(ViewWarehouse, "عرض رصيد المخزن الرئيسي", "View main-warehouse stock", PermissionGroup.Inventory, new[] { QM, Ceo }, PermissionKind.Flag, "مخزن واحد للشركة — مالهاش نطاق"),
        new(ManageWarehouseStock, "استلام من مورد / تسوية / هالك في المخزن", "Supplier receipt / adjustment / wastage in the warehouse", PermissionGroup.Inventory, Array.Empty<UserRole>(), PermissionKind.Flag, "مفتاح — يا شغّال يا مقفول"),
        new(ManageInventoryItems, "إدارة الأصناف واستيرادها", "Manage and import inventory items", PermissionGroup.Inventory, new[] { QM }, PermissionKind.Flag, "الأصناف واحدة للشركة كلها — مالهاش نطاق"),
        new(FulfillStockRequests, "تجهيز وشحن طلبات الفروع", "Prepare and ship branch orders", PermissionGroup.Inventory, Array.Empty<UserRole>(), PermissionKind.Flag, "مفتاح — بيشوف طلبات كل الفروع"),
        new(CreateStockRequests, "طلب بضاعة من المخزن", "Order goods from the warehouse", PermissionGroup.Inventory, new[] { BM }, PermissionKind.Scope, "النطاق = يطلب لأنهي فروع"),
        new(ConfirmStockReceipt, "تأكيد استلام طلبات الفرع", "Confirm receipt of branch orders", PermissionGroup.Inventory, new[] { BM }, PermissionKind.Scope, "النطاق = يأكد استلام أنهي فروع"),
        new(ViewAllStockRequests, "عرض طلبات البضاعة (للمتابعة)", "View goods orders (read-only)", PermissionGroup.Inventory, new[] { QM, Ceo }, PermissionKind.Scope, "النطاق = طلبات أنهي فروع يشوفها"),
        // 2026-11-28: Inventory phase 2. SystemAdmin gets none. ManageOpeningBalances is also granted to the «مدير المخزن»
        // position by the data step of sql/AddBranchInventory.sql (found by the key it holds, FulfillStockRequests).
        new(ViewBranchInventory, "عرض جرد الفروع وتقاريره", "View branch inventory and its reports", PermissionGroup.Inventory, new[] { BM, QM, Ceo, Ops }, PermissionKind.Scope, "النطاق = جرد أنهي فروع يشوفه (وملخص الشهر وتقرير الطلبات)"),
        new(EnterBranchInventory, "تسجيل جرد الفرع اليومي وتقفيله", "Enter and close the branch daily inventory", PermissionGroup.Inventory, new[] { BM }, PermissionKind.Scope, "النطاق = يجرد أنهي فروع"),
        new(UnlockBranchInventoryDay, "فتح يوم جرد متقفل (بسبب)", "Reopen a closed inventory day (with a reason)", PermissionGroup.Inventory, new[] { QM }, PermissionKind.Flag, "مفتاح — والفرع لازم يكون في نطاق عرضه"),
        new(ConfirmStockTransfer, "تأكيد استلام التحويلات الواردة", "Confirm incoming transfers", PermissionGroup.Inventory, new[] { BM }, PermissionKind.Scope, "النطاق = يأكد تحويلات أنهي فروع"),
        new(ManageOpeningBalances, "الرصيد الافتتاحي (رفع الشيت)", "Opening balances (sheet upload)", PermissionGroup.Inventory, new[] { QM }, PermissionKind.Flag, "مفتاح — للمخزن الرئيسي ولأي فرع قبل أول يوم متقفل"),
        // 2026-11-28: menu & recipes (inventory phase 3). SystemAdmin gets none. The «مدير المخزن» position also gets ViewMenu
        // + ViewMenuCosts from the data step of sql/AddMenuAndRecipes.sql (found by the key it holds, FulfillStockRequests) —
        // ViewMenuCosts on a holder of ManageInventoryItems = the unit bridge + cost fields on the item page.
        new(ViewMenu, "عرض المنيو", "View the menu", PermissionGroup.Menu, new[] { BM, QM, Ceo, Ops }, PermissionKind.Scope, "النطاق = أسعار وإتاحة أنهي فروع يشوفها (المنيو الرئيسي للكل)"),
        new(ViewMenuCosts, "عرض تكلفة المنتجات والهامش", "View product costs and margins", PermissionGroup.Menu, new[] { QM, Ceo, Ops }, PermissionKind.Flag, "مفتاح — التكلفة واحدة للشركة كلها"),
        new(ManageProducts, "إدارة المنتجات والوصفات والتصنيفات", "Manage products, recipes and categories", PermissionGroup.Menu, new[] { QM }, PermissionKind.Flag, "المنيو الرئيسي واحد للشركة كلها — مالهاش نطاق"),
        new(ManageBranchMenu, "التحكم في منيو الفرع (الإتاحة والسعر)", "Control the branch menu (availability and price)", PermissionGroup.Menu, new[] { BM, QM }, PermissionKind.Scope, "النطاق = يتحكم في منيو أنهي فروع"),
        // 2026-12-01: built-in POS («نقطة البيع», inventory phase 4). SystemAdmin gets none. UsePos is also granted by the data
        // step of sql/AddPos.sql to every position holding EnterSales with scope «فروعه» (the «كاشير» position — found by the
        // key, never by name). A cashier holds neither VoidPosOrders nor RefundPosOrders.
        new(UsePos, "البيع من نقطة البيع (كاشير)", "Sell on the point of sale (cashier)", PermissionGroup.Pos, new[] { BM }, PermissionKind.Scope, "النطاق = يبيع في أنهي فروع (والفرع لازم يكون مفعّل عليه نقطة البيع)"),
        new(ViewPosOrders, "عرض طلبات نقطة البيع", "View point-of-sale orders", PermissionGroup.Pos, new[] { BM, QM, Ceo, Ops }, PermissionKind.Scope, "النطاق = طلبات أنهي فروع يشوفها (الكاشير بيشوف طلبات شيفته بس من غيرها)"),
        new(VoidPosOrders, "إلغاء طلب مدفوع (نفس الشيفت، بسبب)", "Void a paid order (same shift, with a reason)", PermissionGroup.Pos, new[] { BM, QM }, PermissionKind.Scope, "النطاق = يلغي طلبات أنهي فروع"),
        new(RefundPosOrders, "مرتجع طلب (بسبب)", "Refund an order (with a reason)", PermissionGroup.Pos, new[] { BM, QM }, PermissionKind.Scope, "النطاق = يعمل مرتجع لطلبات أنهي فروع"),
        new(ManagePosSettings, "إعدادات نقطة البيع (الإيصال وتفعيل الفروع)", "POS settings (receipt and branch switch)", PermissionGroup.Pos, new[] { QM }, PermissionKind.Flag, "مفتاح — للشركة كلها"),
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
        PermissionGroup.Sales => "المبيعات",
        PermissionGroup.Inventory => "المخزن",
        PermissionGroup.Menu => "المنيو والوصفات",
        PermissionGroup.Pos => "نقطة البيع",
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
