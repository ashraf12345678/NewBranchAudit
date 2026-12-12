namespace BranchAudit.WebApi.Authorization;

/// <summary>
/// Authorization: names *what actions* a signed-in user may perform. Kept deliberately
/// separate from Data Scope (*which branch data* they see — see Services/IBranchAccessService.cs).
/// Each policy is registered against one or more roles in Program.cs; resource controllers
/// declare [Authorize(Policy = Policies.X)] instead of repeating role lists, so "who can do
/// what" lives in one place instead of being re-decided per role-controller as it was before
/// this refactor (BranchManagerController/SupervisorController/QualityManagerController each
/// hardcoding their own single-role [Authorize(Roles = "...")]).
/// </summary>
public static class Policies
{
    /// <summary>View ticket lists/details for whatever branch(es) are in the caller's data scope.</summary>
    public const string ViewTickets = nameof(ViewTickets);

    /// <summary>
    /// Open a new manually-reported ticket for one's own branch (BranchManager only, 2026-09-15
    /// — the "إنشاء تذكرة جديدة" quick action on the Branch Manager's home dashboard). Ticket
    /// already had a CreatedManually flag and everything else this needs; there was just no UI
    /// entry point for it yet. Scoped to BranchManager only for now — whether a Supervisor should
    /// also be able to open one is still an open question from `ticket-workflow-assignment-
    /// resolution-closure-rules.md`.
    /// 2026-10-07: + QualityManager and OperationsManager, for any active branch (required «الفرع» picker).
    /// </summary>
    public const string CreateTickets = nameof(CreateTickets);

    /// <summary>
    /// Mark a ticket Resolved (Handler action). 2026-09-15: replaces the old CloseTickets — a
    /// Handler can no longer close a ticket directly, only resolve it and hand it to
    /// QualityManager for validation (see ValidateTickets below).
    ///
    /// 2026-09-16: this policy alone no longer decides *who* may resolve a given ticket — it only
    /// gates entry to the action for any of the three roles now (a department manager can be a
    /// Supervisor or QualityManager, not just BranchManager). The real check is inside
    /// TicketsController.Resolve: a ticket with a department assigned
    /// (Ticket.AssignedToDepartmentId) may only be resolved by that department's manager
    /// (ApplicationUser.ManagedDepartmentId); a ticket with no department keeps the original rule
    /// — any BranchManager with access to that ticket's branch.
    /// </summary>
    public const string ResolveTickets = nameof(ResolveTickets);

    /// <summary>
    /// Validate a Resolved ticket (Validator action): approve it (→ Closed) or reject it
    /// (→ Reopened, with feedback). QualityManager only. 2026-09-15.
    /// </summary>
    public const string ValidateTickets = nameof(ValidateTickets);

    /// <summary>Start/submit a branch visit (Audit) and view one's own visit history/reports.</summary>
    public const string SubmitVisits = nameof(SubmitVisits);

    /// <summary>View any visit's full report, for any branch. QualityManager only.</summary>
    public const string ViewAnyVisit = nameof(ViewAnyVisit);

    /// <summary>
    /// Create/manage branches. 2026-09-19: registered against fullAdminRoles + SystemAdmin
    /// (see Program.cs's adminAreaRoles) — SystemAdmin's whole job is the 5 admin-area
    /// resources this and the other Manage* policies below gate.
    /// </summary>
    /// <remarks>2026-10-09 (positions plan, phase 0): SystemAdmin ONLY (incl. branch-manager assignment) — QualityManager/OperationsManager lost it.</remarks>
    public const string ManageBranches = nameof(ManageBranches);

    /// <summary>Create supervisors and manage their branch assignments. 2026-09-19: fullAdminRoles + SystemAdmin (adminAreaRoles).</summary>
    /// <remarks>2026-10-09 (positions plan, phase 0): SystemAdmin ONLY — QualityManager/OperationsManager lost it.</remarks>
    public const string ManageSupervisors = nameof(ManageSupervisors);

    /// <summary>
    /// View every system user regardless of role, and create new employee accounts (assigning
    /// any UserRole role at creation time — including SystemAdmin itself, 2026-09-19). Broader
    /// than ManageSupervisors, which only ever covers Supervisor-role users and their branch
    /// assignments. 2026-09-19: registered against fullAdminRoles + SystemAdmin (adminAreaRoles).
    /// </summary>
    /// <remarks>2026-10-09 (positions plan, phase 0): SystemAdmin ONLY — QualityManager/OperationsManager lost it.</remarks>
    public const string ManageEmployees = nameof(ManageEmployees);

    /// <summary>Manage audit templates, categories, questions and ticket types. 2026-09-19: fullAdminRoles + SystemAdmin (adminAreaRoles).</summary>
    /// <remarks>2026-10-09: no longer gates TicketTypes (see ManageTicketTypes); still adminAreaRoles (QM keeps templates + questions).</remarks>
    public const string ManageTemplates = nameof(ManageTemplates);

    /// <summary>
    /// 2026-10-09 (positions plan, phase 0): ticket types (incl. «نوع صيانة», TicketType.IsMaintenance) —
    /// split out of ManageTemplates so QualityManager keeps templates/questions while ticket types become
    /// SystemAdmin ONLY. Gates TicketTypesController.
    /// </summary>
    public const string ManageTicketTypes = nameof(ManageTicketTypes);

    /// <summary>
    /// Create/manage departments (teams tickets can be routed to) and set their manager.
    /// 2026-09-16, QualityManager-tier only (fullAdminRoles); widened 2026-09-19 to also
    /// include SystemAdmin (adminAreaRoles) — Departments is one of SystemAdmin's 5 scoped
    /// admin-area resources.
    /// </summary>
    /// <remarks>2026-10-09 (positions plan, phase 0): SystemAdmin ONLY — QualityManager/OperationsManager lost it.</remarks>
    public const string ManageDepartments = nameof(ManageDepartments);

    /// <summary>
    /// Create/manage Visits — assign a Supervisor a Branch + AuditTemplate + date, with optional
    /// recurrence (VisitsController.Index/Create). Renamed from ManageScheduledVisits 2026-09-19
    /// when Visit became the audit process's entry point. QualityManager-tier per the request,
    /// registered against the same admin-tier role set as every other Manage* policy in this
    /// codebase (fullAdminRoles) — same convention DepartmentsController/BranchesController
    /// already document as "QualityManager-only" while actually covering all three admin roles.
    /// </summary>
    public const string ManageVisits = nameof(ManageVisits);

    /// <summary>
    /// View the Admin hub (Dashboard/Admin — links into Branches/Employees/Supervisors/
    /// Questions/Departments management). QualityManager, OperationsManager (MaintenanceManager removed 2026-10-06)
    /// — the "full admin" roles (2026-09-16). Deliberately excludes CEO: the hub links
    /// straight into edit/create screens, which CEO must not reach — see
    /// ViewExecutiveDashboard below for CEO's actual (read-only) home.
    ///
    /// 2026-09-19: also still gates InvoicesController — deliberately NOT widened to
    /// SystemAdmin (see ViewAdminHub below), since Invoices isn't one of the admin-area
    /// resources SystemAdmin was scoped to.
    /// </summary>
    public const string ViewDashboard = nameof(ViewDashboard);

    /// <summary>
    /// Reach the Admin hub itself (DashboardController.Admin — the page with the cards linking
    /// into Branches/Employees/Supervisors/Departments/Questions). 2026-09-19: split out of
    /// ViewDashboard specifically so SystemAdmin (narrowly scoped to just the admin-area
    /// resource screens) can land on the hub without also picking up ViewDashboard's other use
    /// (InvoicesController) as a side effect. fullAdminRoles keep reaching Admin() exactly as
    /// before — this policy is a superset of ViewDashboard's role list, not a replacement.
    /// </summary>
    public const string ViewAdminHub = nameof(ViewAdminHub);

    /// <summary>
    /// Upload/remove the company logo shown in the audit report header (CompanySettingsController,
    /// "شعار الشركة" section on the Admin hub). 2026-09-26: QualityManager only, as literally
    /// requested — narrower than the fullAdminRoles convention other "QualityManager-only"
    /// Manage* policies follow; widen in Program.cs if Operations/Maintenance should manage it too.
    /// </summary>
    public const string ManageCompanySettings = nameof(ManageCompanySettings);

    /// <summary>
    /// View the cross-branch executive Home dashboard (Dashboard/Index — company-wide stats,
    /// per-branch table) and the branch-cards view (Dashboard/BranchesOverview). 2026-09-16:
    /// split out of ViewDashboard so CEO (read-only, no admin-hub access) can reach these two
    /// pure-read screens without also getting into ViewDashboard's management hub. Every role in
    /// ViewDashboard is included here too (MaintenanceManager removed 2026-10-06), so QualityManager/OperationsManager
    /// keep seeing exactly what they saw before this split.
    /// </summary>
    public const string ViewExecutiveDashboard = nameof(ViewExecutiveDashboard);

    /// <summary>
    /// View one's own field-work home dashboard (Dashboard/SupervisorHome). Supervisor only,
    /// 2026-09-16 — mirrors BranchManager's ViewTickets-gated BranchHome and CEO/QualityManager's
    /// ViewExecutiveDashboard-gated Index: each role's own landing page gets a named policy
    /// instead of piggybacking on an unrelated one (SubmitVisits is about starting/submitting an
    /// audit, not about viewing this summary page).
    /// </summary>
    public const string ViewOwnDashboard = nameof(ViewOwnDashboard);

    /// <summary>
    /// 2026-10-02: Employee Assessments (التقييمات) — the exam question bank, exams, assignments,
    /// results, result release and reminders. QualityManager-tier roles (fullAdminRoles). The spec said
    /// "same set as ManageTemplates", but ManageTemplates also includes SystemAdmin, and the same spec
    /// says SystemAdmin gets neither assessment policy — so this is fullAdminRoles, not adminAreaRoles.
    /// CEO is excluded too.
    /// </summary>
    public const string ManageAssessments = nameof(ManageAssessments);

    /// <summary>
    /// 2026-10-02: take assigned exams («تقييماتي»). BranchManager only for now. The policy only gates
    /// the role; every action also checks AssessmentAssignment.AssignedToUserId == the current user.
    /// Assignments target a user, so widening this to other roles later needs no model change.
    /// </summary>
    public const string TakeAssessments = nameof(TakeAssessments);

    /// <summary>
    /// 2026-10-06: Maintenance module («الصيانة») — read the maintenance screens (work orders list +
    /// details). MaintenanceManager, OperationsManager, QualityManager and CEO (read-only: CEO has no
    /// maintenance write policy). Rows are still scoped: full-access roles see every branch, the
    /// MaintenanceManager only work orders on tickets routed to the department it manages
    /// (Services/WorkOrderService.Scoped). SystemAdmin never gets it.
    /// </summary>
    public const string ViewMaintenance = nameof(ViewMaintenance);

    /// <summary>
    /// 2026-10-06: move work orders through assessment / quotations / nomination / «بدون تكلفة» /
    /// execution, and manage assets and suppliers. MaintenanceManager only. Never approves spend.
    /// </summary>
    public const string ManageWorkOrders = nameof(ManageWorkOrders);

    /// <summary>
    /// 2026-10-06: approve/reject nominated quotations (and, from phase 2, invoices) and the approval queue.
    /// 2026-10-07: OperationsManager OR QualityManager — whoever acts first; one decision is enough
    /// (MaintenanceApprovalsController claims the row atomically, so the second one is refused).
    /// Never the MaintenanceManager, CEO or SystemAdmin. «مدفوعة» + settings/budget → ManageMaintenanceFinance.
    /// </summary>
    public const string ApproveMaintenanceSpend = nameof(ApproveMaintenanceSpend);

    /// <summary>
    /// 2026-10-07: split out of ApproveMaintenanceSpend when the QualityManager joined it — mark an invoice
    /// «مدفوعة», edit the maintenance settings and the monthly budget. OperationsManager ONLY (rights unchanged).
    /// </summary>
    public const string ManageMaintenanceFinance = nameof(ManageMaintenanceFinance);

    /// <summary>
    /// 2026-10-06 (maintenance phase 2): stage 7 — «تم الاستلام» / reject the maintenance work at the branch.
    /// BranchManager ONLY, and every action also checks IBranchAccessService + that the caller manages the
    /// ticket's branch. Never the MaintenanceManager.
    /// </summary>
    public const string ConfirmMaintenanceWork = nameof(ConfirmMaintenanceWork);

    /// <summary>
    /// 2026-10-07: «إنشاء أوامر العمل الناقصة» (WorkOrdersController.Backfill — preview, then confirm).
    /// QualityManager + OperationsManager. Never the MaintenanceManager, CEO or SystemAdmin.
    /// </summary>
    public const string BackfillWorkOrders = nameof(BackfillWorkOrders);

    /// <summary>
    /// 2026-10-09 — TEMPORARY «إعادة الزيارة» on/off switch (CompanySettings.AllowAuditRevisit,
    /// AuditRevisitSettingsController, the «إعادة الزيارة (مؤقت)» card on Dashboard/Admin).
    /// QualityManager + SystemAdmin, as requested. Using the feature itself is SubmitVisits + own visit,
    /// or RevisitAnyVisit (QualityManager) on any supervisor's visit.
    /// </summary>
    public const string ToggleAuditRevisit = nameof(ToggleAuditRevisit);

    /// <summary>
    /// 2026-10-09 — TEMPORARY «إعادة الزيارة» on ANY supervisor's completed visit (button on Audits/Details).
    /// QualityManager only. Same switch + AuditRevisitRules as the supervisor's own revisit; the audit,
    /// its tickets and its report stay in the supervisor's name (Audit.UpdatedBy = the QM).
    /// </summary>
    public const string RevisitAnyVisit = nameof(RevisitAnyVisit);

    /// <summary>
    /// 2026-10-09: «زيارة مجمّعة» decisions on the group page (VisitGroupsController.Close — «إقفال
    /// بالأجزاء المكتملة», and Reschedule — «تأجيل الجزء الناقص»). QualityManager only, as specified
    /// ("a QualityManager decides"). Viewing the group page / combined PDF is ViewAnyVisit (same audience as
    /// audit reports); scheduling/cancelling a group is ManageVisits (same as a single visit). Never SystemAdmin.
    /// </summary>
    public const string DecideVisitGroups = nameof(DecideVisitGroups);

    /// <summary>2026-10-09 (positions plan, phase 2): the branch-manager home + every "acts as a branch manager"
    /// rule (own-branch tickets, no branch picker, branch-manager lists). Seeded on «مدير فرع».</summary>
    public const string ViewBranchHome = nameof(ViewBranchHome);

    /// <summary>2026-10-09 (phase 2): Dashboard/Index renders the Quality dashboard (+ QualityPart). Seeded on «مدير الجودة».</summary>
    public const string ViewQualityDashboard = nameof(ViewQualityDashboard);

    /// <summary>2026-10-09 (phase 2): Dashboard/Index renders the Operations home. Seeded on «مدير التشغيل».</summary>
    public const string ViewOperationsDashboard = nameof(ViewOperationsDashboard);

    /// <summary>
    /// 2026-10-09 (positions plan, phase 3): positions («المسميات»), the permission matrix («مصفوفة الصلاحيات») and
    /// the hierarchy («الهيكل التنظيمي») — PositionsController + PermissionsController. SystemAdmin ONLY, fixed in code
    /// (decision 6), never in the matrix.
    /// </summary>
    public const string ManagePositions = nameof(ManagePositions);

    /// <summary>2026-10-13: Coffee Calibration («معايرة القهوة») — the branch page + the network page (CalibrationsController).
    /// BranchManager + QualityManager. Rows are always scoped through IBranchAccessService (BM = its branch, QM = all).</summary>
    public const string ViewCalibrations = nameof(ViewCalibrations);

    /// <summary>2026-10-13: log / edit today's shift calibration (Calibrations/Create, Edit). BranchManager only; every
    /// action also checks the branch is in scope, and Edit only on the session's own business date (AppClock.Today).</summary>
    public const string SubmitCalibrations = nameof(SubmitCalibrations);

    /// <summary>2026-10-13: «الوصفات القياسية» (CoffeeRecipesController). QualityManager only.</summary>
    public const string ManageCoffeeRecipes = nameof(ManageCoffeeRecipes);

    /// <summary>2026-10-21: Sales («المبيعات») — «المبيعات اليومية» + «ملخص المبيعات» (SalesDailyController, SalesSummaryController).
    /// BranchManager (its branches), QualityManager, OperationsManager, CEO (read-only). Rows always scoped through
    /// IBranchAccessService; ?branchId= outside the scope → 403.</summary>
    public const string ViewSales = nameof(ViewSales);

    /// <summary>2026-10-21 (2026-10-24: per shift): «تسجيل الشيفت» (SalesEntryController) — the cashier of the shift (a «كاشير»
    /// position created by the SystemAdmin, scope «فروعه») and the BranchManager (its branches; picks a free shift). Business day
    /// only, own shift only.</summary>
    public const string EnterSales = nameof(EnterSales);

    /// <summary>2026-10-24: approve a branch day / return a closed shift to its cashier (SalesDailyController.ApproveDay,
    /// ReturnShift). BranchManager (its branches).</summary>
    public const string ApproveSalesDay = nameof(ApproveSalesDay);

    /// <summary>2026-10-21: «إعدادات المبيعات» — delivery apps, commission rates, payment-method toggles (SalesSettingsController).
    /// QualityManager + OperationsManager.</summary>
    public const string ManageSalesSettings = nameof(ManageSalesSettings);

    /// <summary>2026-10-21: unlock an approved sales day for editing (SalesEntryController.Unlock). QualityManager; the
    /// branch must also be in the caller's scope.</summary>
    public const string UnlockSalesDay = nameof(UnlockSalesDay);

    // 2026-11-22: Inventory («المخزن»), phase 1 — catalog group «المخزن». SystemAdmin holds none of them.
    /// <summary>«رصيد المخزن» read-only (WarehouseController.Index / Movements). مدير المخزن + مدير الجودة + الرئيس التنفيذي.</summary>
    public const string ViewWarehouse = nameof(ViewWarehouse);

    /// <summary>Supplier receipt / count adjustment / wastage in the main warehouse (WarehouseController POSTs). مدير المخزن.</summary>
    public const string ManageWarehouseStock = nameof(ManageWarehouseStock);

    /// <summary>«الأصناف» — create / edit / deactivate, sections, the .xlsx import (InventoryItemsController). مدير الجودة + مدير المخزن.</summary>
    public const string ManageInventoryItems = nameof(ManageInventoryItems);

    /// <summary>«طلبات الفروع» — approve (partial) / reject / ship (StockInboxController). مدير المخزن; sees every branch.</summary>
    public const string FulfillStockRequests = nameof(FulfillStockRequests);

    /// <summary>«طلب بضاعة» — draft / submit / cancel a branch order (StockRequestsController). مدير فرع, scope «فروعه»
    /// (IOrgScopeService.ScopeAsync per action).</summary>
    public const string CreateStockRequests = nameof(CreateStockRequests);

    /// <summary>«استلام الطلب» — confirm what arrived (StockRequestsController.Receive). مدير فرع, scope «فروعه».</summary>
    public const string ConfirmStockReceipt = nameof(ConfirmStockReceipt);

    /// <summary>Read-only list + details of branch orders. مدير الجودة + الرئيس التنفيذي (scope الكل).</summary>
    public const string ViewAllStockRequests = nameof(ViewAllStockRequests);

    // 2026-11-28: Inventory phase 2 — catalog group «المخزن». SystemAdmin holds none of them.
    /// <summary>«جرد اليوم» read-only, «سجل الجرد», «ملخص الشهر», «تقرير الطلبات والاستلام» (BranchInventory / InventoryReports).
    /// مدير فرع = «فروعه»; مدير الجودة, الرئيس التنفيذي, مدير التشغيل = الكل.</summary>
    public const string ViewBranchInventory = nameof(ViewBranchInventory);

    /// <summary>Type on and close «جرد اليوم» (BranchInventoryController.SaveEntry / Close). مدير فرع, scope «فروعه».</summary>
    public const string EnterBranchInventory = nameof(EnterBranchInventory);

    /// <summary>Reopen a closed inventory day with a reason (BranchInventoryController.Reopen). مدير الجودة; the branch must
    /// also be in the caller's ViewBranchInventory scope.</summary>
    public const string UnlockBranchInventoryDay = nameof(UnlockBranchInventoryDay);

    /// <summary>«تحويلات واردة» — confirm what arrived from another branch (StockTransfersController.Receive). مدير فرع, «فروعه».</summary>
    public const string ConfirmStockTransfer = nameof(ConfirmStockTransfer);

    /// <summary>«الرصيد الافتتاحي» — the .xlsx upload for a branch (before its first closed day) or the main warehouse
    /// (OpeningBalancesController). مدير الجودة + «مدير المخزن».</summary>
    public const string ManageOpeningBalances = nameof(ManageOpeningBalances);

    // 2026-11-28: Menu & recipes (inventory phase 3) — catalog group «المنيو والوصفات». SystemAdmin holds none of them.
    /// <summary>«المنيو» (MenuController) — the HQ menu; the scope = which branches' effective prices it may view.
    /// مدير فرع = «فروعه»; مدير الجودة, الرئيس التنفيذي, مدير التشغيل, «مدير المخزن» = الكل.</summary>
    public const string ViewMenu = nameof(ViewMenu);

    /// <summary>Costs, margins, «تكلفة المنتجات», «أين يُستخدم الصنف»; with ManageInventoryItems also the unit bridge + cost
    /// fields of the item page. مدير الجودة, الرئيس التنفيذي, مدير التشغيل, «مدير المخزن» — NOT مدير الفرع by default.</summary>
    public const string ViewMenuCosts = nameof(ViewMenuCosts);

    /// <summary>Products, sizes, recipes, menu categories (ProductsController, ProductCategoriesController); also the unit
    /// bridge + cost fields of the item page. مدير الجودة.</summary>
    public const string ManageProducts = nameof(ManageProducts);

    /// <summary>«منيو الفرع» (BranchMenuController) — availability + price per size for the branches in scope. مدير فرع =
    /// «فروعه»; مدير الجودة = الكل.</summary>
    public const string ManageBranchMenu = nameof(ManageBranchMenu);

    // 2026-12-01: built-in POS («نقطة البيع», inventory phase 4) — catalog group «نقطة البيع». SystemAdmin holds none of them.
    /// <summary>The cashier screen (PosController): open his own shift, sell, hold, close the shift. Scope «فروعه» = the
    /// branches he sells in (the branch must also be switched ON). مدير فرع + every position holding EnterSales «فروعه» (كاشير).</summary>
    public const string UsePos = nameof(UsePos);

    /// <summary>«طلبات نقطة البيع» — every shift / day of the branches in scope (PosOrdersController). مدير فرع «فروعه»;
    /// مدير الجودة, الرئيس التنفيذي, مدير التشغيل = الكل. (A cashier without it sees only his own shift.)</summary>
    public const string ViewPosOrders = nameof(ViewPosOrders);

    /// <summary>Void a paid order on a still-open shift (reason required). مدير فرع «فروعه»; مدير الجودة الكل. Not the cashier.</summary>
    public const string VoidPosOrders = nameof(VoidPosOrders);

    /// <summary>A refund order (reason required) on an open POS shift of the branch. مدير فرع «فروعه»; مدير الجودة الكل.</summary>
    public const string RefundPosOrders = nameof(RefundPosOrders);

    /// <summary>«إعدادات نقطة البيع»: receipt texts + the per-branch switch (PosSettingsController). مدير الجودة.</summary>
    public const string ManagePosSettings = nameof(ManagePosSettings);
}
