# Organization, positions & dynamic permissions — plan, decisions, status

Started 2026-10-09. Built phase by phase; each phase stops for the product owner's approval.

## Phase status

| Phase | What | Status |
|---|---|---|
| 0 | Organization administration SystemAdmin-only (today's roles) | **Built 2026-10-09, not run** — see `admin-resources.md` → "2026-10-09 — Phase 0" |
| 1 | Foundation: permission catalog, `Position`, `PositionPermission`, `ApplicationUser.PositionId`, permission-based policies (zero behaviour change) | **Built 2026-10-09, not run** — see "Phase 1" below |
| 2 | Remove role-name dependencies (notifications, landing page, maintenance flow, dashboards, seeding) | **Built 2026-10-09, not run** — see "Phase 2" below |
| 3 | Admin screens: «الأقسام والمسميات», «مصفوفة الصلاحيات», «الهيكل التنظيمي», «إضافة موظف» (design: `docs/design/positions-permissions/`) | **Built 2026-10-10, not run** — see "Phase 3" below |
| 4 | Enforce scope + hierarchy (the "branches" scope model must be proposed and approved first) | **Built 2026-10-10, not run** (model approved: `UserBranch`) — see "Phases 4–6" at the end |
| 5 | Branch-addressed routing uses the «فروعه» set (every actor whose «فروعه» contains the branch + holds the key; first one to act wins) | **Built 2026-10-10, not run** — see "Phases 4–6" |
| 6 | Several holders of the parent position: one shared resolver picks the holder(s) whose scope covers the item (escalation, approvals, visibility) | **Built 2026-10-10, not run; resolver smoke test PASSED (18/18, in-memory)** — see "Phases 4–6" |

Cancelled — never build: the «موظف قسم» role, picking a department manager on the Departments screen, and «دور القسم في النظام» on the Departments screen.

## Final product decisions (do not change)

1. Single company, one database. No multi-tenancy.
2. A department («قسم») has one manager and employees.
3. A position («المسمى الوظيفي») belongs to a department (e.g. مشرف, شيف, مدير فرع, مدير التشغيل); company-wide positions (الرئيس التنفيذي, مسؤول النظام) have none. Every employee has exactly one position. Exactly one position per department is «مدير القسم», held by at most one active user; the department manager = the holder of that position (replaces `ApplicationUser.ManagedDepartmentId` as the source of truth — phase 1/2 must say whether the column is kept in sync or every reader migrates).
4. Permissions: a fixed catalog in code (each key guards real code). Dynamic = which positions hold which key, edited in a matrix. Each grant has a scope: Own («خاص») / Department («قسمه») / Branches («فروعه») / All («الكل»).
5. Hierarchy: `ReportsToPositionId` (a tree, no cycles); a department's manager position is above its other positions. Used for exactly three things: visibility of subordinates' work, escalation of overdue items upward, approval routing upward. It never grants managing user accounts.
6. **SystemAdmin only** (fixed in code, never in the matrix, never grantable/removable): departments, positions, the permission matrix, the hierarchy, employees (add/edit/deactivate/role/position/password/invite), supervisor accounts, ticket types (incl. «نوع صيانة»), branches (incl. assigning branch managers). SystemAdmin still never gets ViewDashboard, tickets, visits or audit reports.
7. QualityManager loses all of item 6; keeps templates + questions, visits, ticket approve/reopen, dashboards, assessments, maintenance approvals, the revisit switch — everything else it has today.
8. Department flags: `IsMaintenance` stays (work orders depend on it) and is set only by SQL, never on a screen. `IsOperations`/`IsQuality` are needed only while `RoleDepartmentMapping` exists; once positions carry the department (phase 2) they become unused — mark obsolete in docs, don't drop columns.
9. Tickets: who sees/resolves a department's tickets stays exactly as today — the department's manager.

## Phase 0 — current policy map (today's roles)

Organization administration (item 6) as built in phase 0:

| Policy | Roles | Gates |
|---|---|---|
| `ManageBranches` | SystemAdmin | `BranchesController` (incl. branch-manager assignment) |
| `ManageEmployees` | SystemAdmin | `EmployeesController` |
| `ManageSupervisors` | SystemAdmin | `SupervisorsController` |
| `ManageDepartments` | SystemAdmin | `DepartmentsController` |
| `ManageTicketTypes` *(new)* | SystemAdmin | `TicketTypesController` |
| `ManageTemplates` | QM, Ops, SystemAdmin (unchanged) | `QuestionsController`, `TemplatesController` |

Every other policy is unchanged — see `current-state.md` → Policies. The full "position → permission" seed matrix is written in phase 1.

## Phase 1 inputs noted during phase 0

- Phase 1's catalog has one key per named policy **except** the item-6 administration policies above (`ManageBranches`, `ManageEmployees`, `ManageSupervisors`, `ManageDepartments`, `ManageTicketTypes`), which become the fixed SystemAdmin rule.
- `ManageTemplates` currently also includes SystemAdmin; in a position matrix that grant has to be decided explicitly (keep it on the SystemAdmin position, or drop it).

## Phase 1 — foundation (2026-10-09, built, NOT run)

**Run order (after `sql/AddVisitGroups.sql`):** `sql/AddPositionsAndPermissions.sql` → `sql/SeedDefaultPositions.sql`, both with `sqlcmd -I` (filtered unique indexes). Until the seed runs, every user has no position and the safety net keeps today's role rule — so applying only the migration changes nothing.

### Model
- `Domain/Permissions/PermissionCatalog.cs` — the fixed catalog: 24 keys (constant = policy name), Arabic + English label, group, and `DefaultRoles` (today's role list = Program.cs after phase 0, moved there unchanged). `DefaultScope(key, role)` = the stored scope that describes today's behaviour.
- `Domain/Permissions/DefaultPositions.cs` — the 7 seeded positions (names, department by flag, manager flag, parent, sort) + `GrantsFor(role)`.
- `Position` (table `Positions`): `Name`, `NameEn`, `DepartmentId?`, `IsDepartmentManager`, `ReportsToPositionId?`, `IsSystem`, `IsActive` (default 1), `SortOrder`, **`LegacyRole`** (deviation: the role a seeded position stands for — unique, null on positions created later; lets phase 1 map role ↔ position with no lookup by name). Filtered unique `IX_Positions_OneManagerPerDepartment` (one active «مدير القسم» position per department) and `IX_Positions_LegacyRole`.
- `PositionPermission` (table `PositionPermissions`): `PositionId` (cascade), `PermissionKey` (64), `Scope` (`PermissionScope` `Own`=0 default / `Department` / `Branches` / `All`, string); unique `(PositionId, PermissionKey)`.
- `ApplicationUser.PositionId` (nullable FK, Restrict).
- **Department manager:** phase 1 keeps `ApplicationUser.ManagedDepartmentId` as the source of truth (nothing reads `IsDepartmentManager` yet). Proposal for phase 2 — needs your OK: every reader of `ManagedDepartmentId` (TicketHandlerService, SidebarDataService, WorkOrderService, BranchHomeService, DepartmentSetupService, DepartmentsController) moves to "the active holder of the department's manager position"; the column is kept in sync for one release, then dropped.

### Authorization
- `WebApi/Authorization/PermissionAuthorization.cs`: `PermissionRequirement(key)`; `IPermissionService` (user → PositionId and position → grants, both in `IMemoryCache` for 10 min; `InvalidateUser` / `InvalidateAll` via a generation counter); `PermissionAuthorizationHandler` (succeeds when the user's active position holds the key).
- `Program.cs`: every catalog key is registered as a policy of the same name with that requirement; `ManageBranches/Employees/Supervisors/Departments/TicketTypes` stay `RequireRole(SystemAdmin)` (decision 6). `fullAdminRoles` / `adminAreaRoles` are gone.
- **Safety net:** a user with no PositionId → the key's `DefaultRoles` against the user's roles, plus a logged warning (`User {UserId} has no position …`).
- No policy had extra requirements beyond roles (branch checks live in controllers/services and are unchanged).
- `EmployeesController.Create/Update`: the picked role's seeded position (`Services/RolePositions.ForRoleAsync`, by `LegacyRole`) goes into `PositionId`; a role change also calls `IPermissionService.InvalidateUser`.

### Catalog (24 keys; labels in `PermissionCatalog.All`)

| Group | Keys |
|---|---|
| الزيارات والتدقيق | SubmitVisits, ViewOwnDashboard, ViewAnyVisit, ManageVisits, ManageTemplates, ToggleAuditRevisit, RevisitAnyVisit, DecideVisitGroups |
| التذاكر | ViewTickets, CreateTickets, ResolveTickets, ValidateTickets |
| الصيانة | ViewMaintenance, ManageWorkOrders, ApproveMaintenanceSpend, ManageMaintenanceFinance, ConfirmMaintenanceWork, BackfillWorkOrders |
| التقييمات | ManageAssessments, TakeAssessments |
| الإدارة | ViewDashboard, ViewExecutiveDashboard, ViewAdminHub, ManageCompanySettings |

Not in the catalog (SystemAdmin only, fixed): ManageBranches, ManageEmployees, ManageSupervisors, ManageDepartments, ManageTicketTypes.

### Seeded positions + hierarchy

| Position | LegacyRole | Department (by flag) | مدير القسم | يتبع |
|---|---|---|---|---|
| الرئيس التنفيذي | CEO | — | | — (root) |
| مدير التشغيل | OperationsManager | IsOperations | ✓ | الرئيس التنفيذي |
| مدير الجودة | QualityManager | IsQuality | ✓ | مدير التشغيل |
| مشرف | Supervisor | IsQuality | | مدير الجودة |
| مدير فرع | BranchManager | IsOperations | | مدير التشغيل |
| مدير الصيانة | MaintenanceManager | IsMaintenance | ✓ | مدير التشغيل |
| مسؤول النظام | SystemAdmin | — | | — (second root) |

The manager flag is only set when the flagged department exists and has no active manager position yet.

**Flagged for review:**
1. «مدير الجودة» under «مدير التشغيل» — today QM and Ops are peers with the same admin rights; with this tree, escalation/approval from quality goes to Ops (phase 4). Quality is often kept independent (reporting to the CEO).
2. «مسؤول النظام» is a second root (not under the CEO). Harmless (the hierarchy never grants account management).
3. The seeded manager positions are role-wide: if 2+ active users have the QualityManager / OperationsManager / MaintenanceManager role, they all hold that department's «مدير القسم» position, which decision 3 forbids. Nothing enforces it in phase 1; `SeedDefaultPositions.sql` lists such cases (and every department whose `ManagedDepartmentId` holder isn't the manager position's holder). Needs a decision before phase 2/3.

### Seeded matrix = today's role → policy matrix (parity-checked)

✓ = allowed. Catalog rows = the seeded grants; the 5 SystemAdmin-only rows are the fixed role rule. Scopes: Supervisor = Own (ResolveTickets = Department); BranchManager = Branches (TakeAssessments = Own); MaintenanceManager = Department; everyone else = All (ResolveTickets = Department). 49 grants.

| Policy | Supervisor | BranchManager | QualityManager | OperationsManager | MaintenanceManager | CEO | SystemAdmin |
|---|---|---|---|---|---|---|---|
| `ApproveMaintenanceSpend` | · | · | ✓ | ✓ | · | · | · |
| `BackfillWorkOrders` | · | · | ✓ | ✓ | · | · | · |
| `ConfirmMaintenanceWork` | · | ✓ | · | · | · | · | · |
| `CreateTickets` | · | ✓ | ✓ | ✓ | · | · | · |
| `DecideVisitGroups` | · | · | ✓ | · | · | · | · |
| `ManageAssessments` | · | · | ✓ | ✓ | · | · | · |
| `ManageBranches` | · | · | · | · | · | · | ✓ |
| `ManageCompanySettings` | · | · | ✓ | · | · | · | · |
| `ManageDepartments` | · | · | · | · | · | · | ✓ |
| `ManageEmployees` | · | · | · | · | · | · | ✓ |
| `ManageMaintenanceFinance` | · | · | · | ✓ | · | · | · |
| `ManageSupervisors` | · | · | · | · | · | · | ✓ |
| `ManageTemplates` | · | · | ✓ | ✓ | · | · | ✓ |
| `ManageTicketTypes` | · | · | · | · | · | · | ✓ |
| `ManageVisits` | · | · | ✓ | ✓ | · | · | · |
| `ManageWorkOrders` | · | · | · | · | ✓ | · | · |
| `ResolveTickets` | ✓ | ✓ | ✓ | ✓ | · | · | · |
| `RevisitAnyVisit` | · | · | ✓ | · | · | · | · |
| `SubmitVisits` | ✓ | · | · | · | · | · | · |
| `TakeAssessments` | · | ✓ | · | · | · | · | · |
| `ToggleAuditRevisit` | · | · | ✓ | · | · | · | ✓ |
| `ValidateTickets` | · | · | ✓ | ✓ | · | · | · |
| `ViewAdminHub` | · | · | ✓ | ✓ | · | · | ✓ |
| `ViewAnyVisit` | · | · | ✓ | ✓ | · | · | · |
| `ViewDashboard` | · | · | ✓ | ✓ | · | · | · |
| `ViewExecutiveDashboard` | · | · | ✓ | ✓ | · | ✓ | · |
| `ViewMaintenance` | · | · | ✓ | ✓ | ✓ | ✓ | · |
| `ViewOwnDashboard` | ✓ | · | · | · | · | · | · |
| `ViewTickets` | · | ✓ | ✓ | ✓ | · | ✓ | · |

**Parity check (2026-10-09, offline):** a scratch app registered the OLD `AddAuthorization` block (copied verbatim from Program.cs before phase 1) and the NEW one (catalog + `PermissionAuthorizationHandler`), then evaluated all 29 policies for a user of each of the 7 roles — (a) with the seeded position and its grants, (b) with no position (safety net). **0 mismatches** in both. The grants VALUES in `sql/SeedDefaultPositions.sql` were generated from the same `DefaultPositions.GrantsFor` the check used.

### Remaining role-name dependencies (phase 2's input)

Role checks still deciding behaviour (untouched in phase 1, as specified):

| Where | What it does |
|---|---|
| `Services/RoleLandingPage.cs:21-38`, `AccountController.cs:201` (login), `HomeController.cs:22`, `NotificationsController.cs:61` | Landing page by role. |
| `Services/BranchAccessService.cs:39-41, 64, 73` | Full branch access = QM/Ops/CEO; BranchManager = ManagedBranchId; Supervisor = SupervisorBranch. |
| `Controllers/DashboardController.cs:54, 70, 179` | Which home (QM dashboard / Ops home / exec) by role. |
| `Views/Dashboard/Index.cshtml:13-16` | isCEO / isQuality / isOps / isMaintenance → dashboard parts. |
| `Controllers/TicketsController.cs:119, 452, 757, 839`; `Views/Tickets/Index.cshtml:13, 24, 26, 28, 100`; `Views/Tickets/Details.cshtml:11, 160-161` | BranchManager = own-branch list/resolve/no branch picker; canValidate = QM/Ops; maintenance panel by role. |
| `Services/TicketHandlerService.cs:50, 60` | Ticket handler = the branch's BranchManager (by role) / department manager. |
| `Services/BranchHomeService.cs:92` | Branch home only for BranchManager. |
| `Services/MyWorkService.cs:90, 142, 211, 216` | «مهامي»: MaintenanceManager has no tickets; Supervisor gets visits. |
| `Views/Tasks/Index.cshtml:21` | MaintenanceManager-only block. |
| `Views/Audits/_AuditReportDesignB.cshtml:7` | Supervisors don't get ticket links in the report. |
| `Controllers/NotificationsController.cs:50` | MaintenanceManager's ticket notification → work order. |
| `Controllers/MaintenanceHomeController.cs:83-84` | Setup warnings for QM/Ops/MM. |
| `Services/SidebarNavigation.cs:39` + `:149` | «لوحة القيادة» item limited by `Roles: BranchManager`. |
| `Controllers/AuditsApiController.cs:20` | `[Authorize(Roles = "Supervisor")]` on the JSON API. |
| `Services/WorkOrderService.cs:124-128` (ActorRole), `:382-383` (ApproverRole) | Role name written into stage/approval logs. |
| `Controllers/TicketsController.cs:834`, `Controllers/WorkOrdersController.cs:721`, `Services/MaintenanceSettingsService.cs:189-194`, `Services/SidebarDataService.cs:129-135` | Role label shown («أنشأها: … · role», sidebar user card, log rows). |

Recipients chosen by role (notifications):

| Where | Who is notified |
|---|---|
| `Services/NotificationService.cs:42` | MaintenanceManagers (ticket → work-order redirect). |
| `Services/NotificationService.cs:87` (`NotifyRoleAsync`) ← `SubmitAuditCommandHandler.cs:453`, `CloseVisitGroupCommand.cs:59` | All QualityManagers on a group-visit result. |
| `Services/WorkOrderService.cs:298` (`NotifyRolesAsync`) ← `MaintenanceConfirmationsController.cs:63`, `WorkOrdersController.cs:582` | QM + Ops (stage 8 / branch without manager). |
| `Services/WorkOrderService.cs:339-340` | Spend approvers = Ops + QM. |
| `Services/AssessmentAttemptService.cs:363` | QMs on manual grading. |
| `Services/DepartmentSetupService.cs:62` | MaintenanceManagers managing an unflagged department (warning). |

People listed by role (pickers / "who is a supervisor / branch manager"): `AuditsController.cs:442`, `DashboardController.cs:293, 349, 354`, `MaintenanceBranchesController.cs:71`, `TasksController.cs:450`, `TicketsController.cs:806`, `VisitsController.cs:260, 288, 428, 548, 589`, `VisitGroupsController.cs:175, 318`, `SupervisorsController.cs:54, 65`, `BranchesController.cs:84, 159, 252, 281`, `DepartmentsController.cs:81`, `VisitListQuery.cs:108`, `BranchRowsQuery.cs:34`, `AssessmentAssignmentService.cs:61`, `BranchHomeService.cs:408`, `WorkOrderService.cs:284, 290`.

Role management itself (stays — SystemAdmin rule / legacy data): `EmployeesController` (13 refs: assignable roles, role ↔ department picker, AddToRole/RemoveFromRole), `Models/EmployeesViewModels.cs` (14 — role labels/cards), `RoleDepartmentMapping.cs`, `DbSeeder.cs:43, 107, 123`, `MaintenanceDemoSeeder.cs` (dev-only demo users), `PermissionAuthorization.cs:117` (safety net), `Program.cs:168` (SystemAdmin rule), `ICurrentUserService.IsInRole` / `CurrentUserService.cs:22`.

## Phase 2 — role-name dependencies removed (2026-10-09, built, NOT run)

**Decisions taken with the owner:** `ApplicationUser.ManagedDepartmentId` stays the source of truth for "the department manager" (phase 3's screens set it through the «مدير القسم» position and keep it in sync); the hierarchy questions (Quality under Operations, SystemAdmin as a second root) wait for phase 3/4.

**Three new catalog keys** (each replaces a role check that had no matching policy, each guards real code; seeded on the role it replaced): `ViewBranchHome` (مدير فرع — the branch-manager home + every "acts as a branch manager" rule), `ViewQualityDashboard` (مدير الجودة — Dashboard/Index renders the Quality dashboard; QualityPart), `ViewOperationsDashboard` (مدير التشغيل — Dashboard/Index renders the Operations home). Catalog = 27 keys; 52 seeded grants. `sql/SeedDefaultPositions.sql` step 3b and `DbSeeder` top these 3 up even on an already-seeded position.

**New helpers:** `IPermissionService.UserHoldsAsync(user, key)` / `UsersHoldingAsync(key)` (cached) and the static `PermissionHolders.UsersAsync / UserAsync(context, userManager, …)` (uncached) — "who holds key X", with the same no-position safety net. `Services/PositionLabels.ForUserAsync` — someone's job title = position name (role label only without a position). `Services/PositionPlacements.ForRoleAsync` — role → seeded position + its department.

**What each role check became (same result for the 7 seeded positions unless noted):**

| Was | Now |
|---|---|
| `RoleLandingPage` (by role) | `Services/LandingPage.ForAsync`: first allowed of ViewOwnDashboard → SupervisorHome, ViewBranchHome → BranchHome, ViewExecutiveDashboard → Dashboard/Index, ViewMaintenance → MaintenanceHome, ViewAdminHub → Dashboard/Admin. Login builds the principal with `CreateUserPrincipalAsync`. |
| `BranchAccessService`: full access = QM/Ops/CEO; BM = ManagedBranchId; Supervisor = SupervisorBranch | full = ViewExecutiveDashboard; branch = ViewBranchHome → ManagedBranchId; supervised = SubmitVisits → SupervisorBranch. |
| `DashboardController.Index/QualityPart`: QM → quality, Ops → ops home | ViewQualityDashboard / ViewOperationsDashboard. `Views/Dashboard/Index.cshtml` is now only the executive view (role flags fixed: isCEO = true). |
| Tickets: `User.IsInRole(BranchManager)` (list, resolve, branch picker, details) | `ViewBranchHome` (TicketsController.ActsAsBranchManagerAsync / PicksBranchAsync); views: canValidate = ValidateTickets, maintenance panel = ViewMaintenance, branch column = not a branch manager, actions column = branch manager or ValidateTickets. |
| Branch managers list (TicketsController, TicketHandlerService, WorkOrderService, Dashboard, Visits, Tasks, Branches, MaintenanceBranches, BranchRowsQuery) | holders of ViewBranchHome. |
| Supervisors list / "is a supervisor" (Visits, VisitGroups, Audits, Dashboard, Supervisors, VisitListQuery) | holders of SubmitVisits. |
| `MyWorkService`: tickets for everyone but the MaintenanceManager; visits for Supervisors | ticket items for holders of ResolveTickets; visits for holders of SubmitVisits. **Edge:** a CEO who manages a department no longer gets its tickets in «مهامي» (CEO doesn't hold ResolveTickets; it couldn't resolve them anyway). |
| `BranchHomeService`: isBranchManager; QM contacts | ViewBranchHome; contacts = holders of ViewQualityDashboard. |
| `Views/Tasks/Index` MaintenanceManager summary | no ResolveTickets and no SubmitVisits. |
| `_AuditReportDesignB` "not a Supervisor" → ticket links | ViewTickets (the policy of Tickets/Details). |
| `NotificationsController` + `NotificationService.TicketTargetsAsync`: the MaintenanceManager gets work-order links | holds ViewMaintenance but not ViewTickets. |
| `MaintenanceHomeController` setup warnings for QM/Ops/MM | ApproveMaintenanceSpend or ManageWorkOrders. |
| Sidebar «لوحة القيادة» item `Roles: BranchManager` | policy ViewBranchHome; the `Roles` filter was removed from `NavItemDef`. |
| `AuditsApiController [Authorize(Roles = "Supervisor")]` | policy SubmitVisits. |
| `INotificationService.NotifyRoleAsync(QualityManager)` (group-visit result) | `NotifyPermissionHoldersAsync(DecideVisitGroups)`. |
| `WorkOrderService.NotifyRolesAsync(QM, Ops)` (stage 8, branch without manager) | `NotifyHoldersAsync(ValidateTickets)`. |
| Spend approvers = Ops + QM roles | holders of ApproveMaintenanceSpend. |
| Manual-grading notification → QualityManagers | holders of ManageAssessments. **Behaviour change:** «مدير التشغيل» is now notified too (it can grade today as well). Say if it should stay QM-only. |
| DepartmentSetupService: MaintenanceManagers on an unflagged department | holders of ManageWorkOrders. The IsOperations/IsQuality "no flagged department" warnings are gone (obsolete, decision 8) → new warning: a seeded position that should have a department but has none. |
| Exam takers = BranchManagers with a branch | holders of TakeAssessments with a branch. |
| Role labels («أنشأها: … · role», sidebar user card, work-order reporter) | the position name (`PositionLabels`). |
| Employee department = RoleDepartmentMapping(role) | = the position's DepartmentId (`PositionPlacements`; the flag mapping only while the seed hasn't run). `DbSeeder.SyncEmployeeDepartmentsAsync` + seed step 4b do the same for existing users. |

**IsOperations / IsQuality** (decision 8): no longer read for employees; still read only by `RoleDepartmentMapping` (seeding a default position's department, the no-position fallback) and the Departments screen's «دور القسم في النظام» (removed in phase 3). Obsolete — columns kept.

**Still role-based on purpose:** the 5 SystemAdmin-only policies (`RequireRole(SystemAdmin)`, decision 6); the no-position safety net; `EmployeesController` + `_DepartmentRolePicker` + `EmployeesViewModels` + `DepartmentsController` (the screens phase 3 replaces); `DbSeeder` (creates roles, the dev QM user, backfill); `MaintenanceDemoSeeder` (dev demo users); `WorkOrderService.ActorRole/ApproverRole` + `MaintenanceText.RoleLabel` — the role name STORED in work-order / approval logs (legacy audit-trail data, display only); `ICurrentUserService.IsInRole` (unused API).

**Parity (offline, rerun):** 32 policies (27 catalog + 5 SystemAdmin) × 7 roles, with position and via the safety net — 0 mismatches; the 3 new keys were compared with the role checks they replaced.

**Build:** 0 errors, 0 code warnings. **Not verified:** app not run; scripts not applied; the behaviour table above is by code reading + the parity check (no signed-in test per role).

## Phase 3 — admin screens (2026-10-09/10, built, NOT run)

All SystemAdmin only. New policy **`ManagePositions`** (SystemAdmin, fixed `RequireRole` like the other decision-6 policies) gates positions, the matrix and the hierarchy; `ManageDepartments` gates the departments page; `ManageEmployees` the employee screens. Design: `docs/design/positions-permissions/01–05`. Sidebar «الإعدادات»: «الأقسام والمسميات» (was «الأقسام»), «الصلاحيات», «الهيكل التنظيمي». No migration, no SQL.

**A) «الأقسام والمسميات» — `DepartmentsController` rewritten** (Index(`id`, `showDeleted`), Create, Rename, Delete, Restore; `Views/Departments/Index.cshtml`). The 2026-09-16 manager picker, the 2026-10-07 «دور القسم في النظام» picker and `Departments/Edit` + `_SystemRolePicker` are **removed** (cancelled by the owner). Department list (manager or «بدون مدير», employees, positions, read-only «صيانة» badge) + a «على مستوى الشركة» entry for positions with no department. Selected department: manager (= `ManagedDepartmentId` holder, kept in sync with the «مدير القسم» position) and «يتبع» (= the manager position's parent), «تعديل الاسم», «حذف القسم»; positions table («مدير القسم» badge, يتبع, employees, «N صلاحية» → the matrix focused on that column, تعديل / حذف / استرجاع); employees (name, position, branch) + «إضافة موظف للقسم» (→ Employees/Create?departmentId=). Create = name + English name only. **Soft delete** refused for the IsMaintenance department, active members, open tickets (Open/InProgress/Reopened) routed to it, or pending WorkTasks of its members; «عرض المحذوفة» + «استرجاع». Every other department picker already filters `IsActive`.

**Positions — `PositionsController`** (Create, Update, Delete, Restore, Hierarchy, SetParent) + `Services/PositionRules`: name required; «مدير القسم» only inside a department and one active per department; «يتبع» never itself or a descendant (cycle-safe, server-side); a department's non-manager positions must sit under its manager position; soft delete refused while held by an active user, while active positions report to it, or for «مسؤول النظام». Turning «مدير القسم» on/off moves `ManagedDepartmentId` with it (refused when 2+ users hold the position). Every change drops the permission cache (`IPermissionService.InvalidateAll`).

**B) «مصفوفة الصلاحيات» — `PermissionsController`** (Index(`positionId`), Save) + `Views/Permissions/Index.cshtml`: rows = the catalog by area, columns = active positions (+ department); each cell is a real button (aria-label) cycling — → خاص → قسمه → فروعه → الكل; unsaved-changes counter, «تراجع», «حفظ التغييرات» = ONE POST of all changed cells (JSON), validated (active position, catalog key, defined scope), cache dropped; «محدش ماسك الصلاحية دي» on rows nobody holds (live); the fixed SystemAdmin note under the table; the table scrolls inside its box with a sticky first column; leaving with unsaved changes warns.

**C) «الهيكل التنظيمي» — `PositionsController.Hierarchy` / `SetParent`** (`Views/Positions/Hierarchy.cshtml`): indented tree of active positions (CEO card on top), «مدير قسم» badge, department · holder count, vacant positions dashed with «مفيش حد على المسمى»; side panel: «يتبع» select (options exclude the position and its descendants; re-validated on POST), who is under it, and the three effects (الرؤية / التصعيد / الاعتماد — escalation/approval are phase 4).

**D) «إضافة موظف» / edit — `EmployeesController.Create/Update` + `Services/PositionAssignmentService` + `Views/Employees/_PositionPicker.cshtml`** (replaces `_DepartmentRolePicker` and the role cards — removed with `DepartmentRolePickerModel`, `EmployeeRoleInfo`, `DepartmentRoleGroup`): basic data → department chips (active) → position cards in that department (badge, يتبع, permission count) → first sign-in (unchanged). Live summary: position, department, يتبع, «هيقدر يعمل» (each permission + scope), «تعديل صلاحيات المسمى». Posted: `positionId`, `replaceManager`, `previousHolderPositionId`, `branchId`. Rules (server-side, before anything is saved): active position + department; «مسؤول النظام» never given/taken here; nobody changes their own position; a held «مدير القسم» position needs «أيوه، استبدل المدير الحالي» **and the position the current holder moves to** (decision taken here, the plan said "report what position they end up in": the admin picks it — an active non-manager position — so nobody is left without a position, which would fall back to their old role); a branch's manager can only move to a position with a «فروعه» permission; the last active holder of ManageCompanySettings keeps it. Applying keeps the legacy columns in sync: `DepartmentId` = the position's, `ManagedDepartmentId` = its department for a manager position (others cleared), `ManagedBranchId` = the chosen branch for a «فروعه» position, Identity role = the position's `LegacyRole` (none for a new, non-seeded position — roles only matter for SystemAdmin and the no-position safety net); security stamp + cache refreshed for everyone touched. Employees/Index shows the position instead of the role.
**Branch picker = ONE branch (today's `ManagedBranchId`)** for a position with a «فروعه» permission — several branches wait for phase 4's model (needs the owner's OK). A branch that already has another manager is refused (change it on the Branches screen).

**Files:** Controllers `DepartmentsController` (rewritten), `PositionsController`, `PermissionsController` (new), `EmployeesController`; Services `PositionAssignmentService`, `PositionRules` (new), `SidebarNavigation`; Models `DepartmentsViewModels` (rewritten), `PositionsViewModels` (new), `EmployeesViewModels`; Views `Departments/Index` (rewritten), `Positions/Hierarchy`, `Permissions/Index`, `Employees/_PositionPicker` (new), `Employees/Create`, `Edit`, `Index`; removed `Departments/Edit`, `Departments/_SystemRolePicker`, `Employees/_DepartmentRolePicker`; `Authorization/Policies.cs` + `Program.cs` (`ManagePositions`, `PositionAssignmentService`); `Resources/SharedResource.en.resx` (+134 keys).

**Build:** 0 errors, 0 code warnings. **Not verified:** app not run (no screen was opened, no form posted); migrations/seed not applied; the client-side picker/matrix scripts never executed; the Tailwind CDN must pick up the cell classes the matrix script swaps at runtime.

## Phase 4 — PROPOSAL for the «فروعه» (Branches) scope model (2026-10-10) — waiting for the owner's OK

Today: `ApplicationUser.ManagedBranchId` (one branch per user) and one manager per branch. It drives the branch-manager home, the ticket handler of branch tickets, stage-7 maintenance confirmation, «فتح تذكرة» without a picker, and exam takers.

**Proposal — smallest model:**
1. New join table `UserBranch` (`UserId`, `BranchId`, unique pair; FK Restrict) = "the branches this user is responsible for" — read ONLY for the «فروعه» scope (visibility of tickets / visits / audits / tasks / dashboards limited to those branches).
2. `ManagedBranchId` stays exactly what it is: THE branch manager (one per branch). Every rule that needs "the" manager (handler, stage-7 confirmation, BranchHome, exam takers, «مدير الفرع» in reports) keeps using it — no behaviour change for branch managers.
3. Effective «فروعه» set of a user = `UserBranch` rows ∪ { `ManagedBranchId` }. A branch manager therefore needs no `UserBranch` row; an area/regional position (e.g. «مدير منطقة») gets several rows and never becomes a branch's manager.
4. The «إضافة موظف» branch picker becomes a multi-select writing `UserBranch`; the single «مدير الفرع» assignment stays on the Branches screen (`ManagedBranchId`), as today.
5. Migration `AddUserBranches` (new table only, no data step) + `sql/AddUserBranches.sql`.

Then scope enforcement goes into `IBranchAccessService` (Own / Department / Branches / All per permission key) and the shared ticket / visit / audit / task queries; hierarchy visibility, escalation (missed visits, overdue tickets/tasks → holder of the position above, then upward) and approval routing (nearest holder above with the approving permission) follow.

## Phases 4–6 — scope, hierarchy, «فروعه» routing, shared resolver (2026-10-10, built, NOT run)

**Request:** phase 4 (enforce scope + hierarchy; the owner approved the `UserBranch` proposal above with "phase 4"), then phase 5 (branch-addressed routing through the «فروعه» set, first one to act wins) and phase 6 (several holders of a parent position → only the holder(s) whose scope COVERS the item; one shared resolver for escalation, approvals and visibility; smoke test with two area managers).

### Model (migration `20261009222929_AddUserBranchesAndEscalations`, SQL `sql/AddUserBranchesAndEscalations.sql`, not applied)
- `UserBranch` (`UserId`, `BranchId`, unique pair, FKs Restrict) — the «فروعه» branches of a user. **«فروعه» set = UserBranch rows ∪ `ManagedBranchId`** (`BranchAccessService.ResponsibleBranchIdsAsync`, the only place that computes it).
- `Escalation` (`EntityType` string default `Ticket`, `EntityId`, `Level`, `PositionId?` FK Restrict, `CreatedAt`; unique (EntityType, EntityId, Level)) — every escalation step already taken, also when nobody was found.
- `NotificationEntityType.VisitInfo = 7` — an escalated missed visit; opens `Visits/Info` (`EntityLinks`), bell icon `calendar-x`.
- Run order: … `AddVisitGroups.sql` → `AddPositionsAndPermissions.sql` → `SeedDefaultPositions.sql` → **`AddUserBranchesAndEscalations.sql`**. No data step: nobody has UserBranch rows until a SystemAdmin ticks branches on the employee form.

### THE shared resolver — `Services/OrgScopeService.cs` (`IHierarchyResolver` + `IOrgScopeService`, one scoped instance)
- `Coverage` = what one user's grant for one key covers: All → everything; Branches → items whose branch ∈ «فروعه»; Department → items routed to their department or owned by a member of it; Own → their own items. **A manager sees subordinates' work only when it is inside their own coverage — the hierarchy never widens visibility** (phase 6).
- `ScopeAsync(principal, key)` → `ScopeSpec` (query form: `IsAll` / `BranchIds` / `UserIds` / `DepartmentId`). No position → the old branch rule + own items.
- `ResolveUpwardAsync(item, fromUser, key)` → the positions above `fromUser`'s, nearest first; at each, only holders who hold `key` AND whose coverage covers the item. A position with no covering holder is **skipped** and the walk goes on up. Never all holders blindly.
- `RouteApprovalAsync(item, requester, key)` → the first resolved step; if none above covers it → the key's holders anywhere who cover it.
- Phase 5: `BranchActorsAsync(branchId, key)` (every active holder of the key whose «فروعه» contains the branch), `ActorBranchIdsAsync(user, key)`, `BranchesWithActorsAsync(key)`.
- `BranchAccessService` (unchanged interface): the broadest scope among the user's branch-data keys (`BranchDataKeys`) — All → null, Branches → «فروعه», Own/Department → SupervisorBranch rows (old supervisor rule). Same result as before for the 7 seeded positions.

### Phase 4 — where scope is enforced (shared queries, never per-view)
- Tickets: `Index` + `Details` + the sidebar open-ticket count — `ViewTickets` scope (branch ∈ BranchIds, or routed to the scope department / the department they manage, or created by someone the scope covers).
- Audits: `Index` (list + average), `Details`, `ExportPdf` — `ViewAnyVisit` scope (a supervisor's own audits are still allowed).
- Visits: `VisitListQuery.BuildIndexAsync/BuildCsvAsync` (optional `scope`; list, calendar, CSV) + `Info`, `Edit`, `Update`, `Cancel` — `ManageVisits` scope. The dashboard branch profile passes no scope (already branch-checked).
- `VisitGroups` pages — `ViewAnyVisit` scope (group branch, or any part's supervisor).
- `Tasks/Details`: + read-only for a manager ABOVE the assignee whose coverage covers the task (resolver).
- Employee form: the «فروعه» picker is now a **multi-select** (`branchIds` → UserBranch rows via `PositionAssignmentService.SetBranchesAsync`); the managed branch shows checked + locked («مدير الفرع»). **`ManagedBranchId` is no longer set from the employee form — only on the Branches screen.** The "branch already has a manager" refusal is gone (several people may share a branch); the refusal when a branch manager moves to a position without a «فروعه» permission stays. Moving to such a position clears the UserBranch rows.
- **Escalation** — `Services/EscalationService.cs`, run lazily from `SidebarDataService` (static throttle: once per 10 min per process; errors logged, never break a page). Items: missed visits (not done/cancelled, last 60 days), overdue tickets (DueDate < today, not Resolved/Closed/Rejected; owner = first handler), overdue Pending tasks (owner = assignee). Levels 1 / 2 / 3 at ≥ 1 / 3 / 7 days late → the 1st / 2nd / 3rd resolved step above the owner (keys: visits `ManageVisits`, tickets `ViewTickets`, tasks none = broadest branch-data scope). One `Escalation` row per step (PositionId null when nobody covers it — never retried). Stored text is Arabic: «تصعيد (مستوى n): … — متأخر d يوم.» Max 500 items per kind per run.
- **Approval routing** — `WorkOrderService.NotifyRoutedAsync(workOrder, message, key)`. `NotifyApproversAsync` (quotations, invoices: `ApproveMaintenanceSpend`) and the stage-8 «بانتظار الإغلاق» / "no branch actor" notices (`ValidateTickets`: `MaintenanceConfirmationsController.Confirm`, `WorkOrdersController` send-to-branch) go to `RouteApprovalAsync(item = the ticket's branch + department, requester = the signed-in user)`. The approve/close actions themselves are unchanged (any holder may still decide; first one wins as before).

### Phase 5 — every routing point changed («فروعه» + permission; first one to act wins)
| # | Routing point | Was | Now |
|---|---|---|---|
| R1 | `TicketHandlerService.GetHandlerUserIdsAsync` (handler of a branch ticket → new/assigned-ticket notifications, audit-generated tickets, escalation owner) | ViewBranchHome holders with `ManagedBranchId == branch` | `BranchActorsAsync(branch, ResolveTickets)` |
| R2 | `TicketHandlerService.WhereHandledByAsync` («مهامي», BranchHome to-do) | `ManagedBranchId` | `ActorBranchIdsAsync(user, ResolveTickets)` |
| R3 | `TicketsController.CanResolveTicket` (Index, Details, `BranchHomeService` rows) | BranchManager + branch access | `isBranchActor` (branch ∈ the caller's ResolveTickets «فروعه») |
| R4 | `TicketsController.Resolve` | BranchManager + branch access | ResolveTickets «فروعه» + **claim** (conditional UPDATE Status → Resolved in a transaction; the loser gets «التذكرة اتحلت بالفعل — حلّها: {name}») |
| R5 | `TicketsController.Create` — "new ticket on your branch (routed to a department)" notice | `ActiveBranchManagerIdsAsync` | `BranchActorsAsync(branch, ViewTickets)` |
| R6 | `WorkOrderService.ActiveBranchManagerIdsAsync` / `BranchIdsWithActiveManagerAsync` / `NotifyBranchManagersAsync` (stage-7 notice; "branch has no actor" warnings in WorkOrders, the Ops home and lists) | ViewBranchHome + `ManagedBranchId` | `BranchActorsAsync` / `BranchesWithActorsAsync(ConfirmMaintenanceWork)` |
| R7 | `MaintenanceConfirmationsController.Confirm/Reject` | `ManagedBranchId == branch` + branch access | ConfirmMaintenanceWork «فروعه» + **claim** (conditional UPDATE Stage 7 → 8 / 5 in a transaction; the loser gets «تم اتخاذ القرار بالفعل — أكّد/رفض الاستلام: {name}») |
| R8 | `TicketsController.Details` «تأكيد الاستلام» buttons | BranchManager + `ManagedBranchId` | ConfirmMaintenanceWork «فروعه» |
| R9 | `Tickets/Index` stage-7 highlight + «بانتظار تأكيدك» count (the branch-manager decision list) | ViewBranchHome | per row `TicketRow.CanConfirmMaintenance` |

**Not changed on purpose (display or single-person assignment, not routing):** the «مدير الفرع» name on reports / branch rows / visit info (`AuditReportBuilder`, `BranchRowsQuery`, `DashboardController`, `VisitsController.Info`, `MaintenanceBranchesController`); `BranchHome` itself (the branch manager's own page = `ManagedBranchId`); manual «فتح تذكرة» without a picker (uses `ManagedBranchId`; others pick the branch); exam takers (`AssessmentAssignmentService`). **Department task «لفرع» (`TasksController.GetBranchManagersAsync`) still assigns ONE task to the branch manager** — sending it to every «فروعه» actor needs one task per actor + a claim. Waiting for the owner's decision.

### Phase 6 — smoke test (PASSED 2026-10-10, in-memory, real `OrgScopeService` + `PermissionService`)
A scratch console, not in the repo. Tree: Ops (All) ← «مدير منطقة» (Branches) ← {«مدير فرع», «مشرف»}. areaA = branches 1+2, areaB = branch 3; bm1/bm3/bm4 manage branches 1/3/4. Result 18/18:
- Branch 1 → areaA, then ops. Branch 3 → areaB. Branch 4 (no area manager) → skips straight to ops.
- Missed visit at branch 3 → L1 areaB, L2 ops.
- Approvals: bm1 → areaA, bm3 → areaB, bm4 → ops.
- areaA covers branch 1, but not bm3's ticket or the supervisor's visit at branch 3; areaA's query BranchIds = {1, 2}.
- Branch actors: ResolveTickets@1 = {areaA, bm1}; ConfirmMaintenanceWork@3 = {areaB, bm3}; ConfirmMaintenanceWork@2 = {areaA}. Ops (no «فروعه») is never a branch actor.

**Manual smoke test (after the SQL is applied):** create «مدير منطقة» (Branches: ViewTickets, ResolveTickets, ConfirmMaintenanceWork, ApproveMaintenanceSpend, ManageVisits) reporting to «مدير التشغيل», and put two employees on it with different branches. Then:
1. Each sees only their branches' tickets, visits and audits.
2. A ticket at branch 1 notifies bm1 + areaA only. bm1 resolves; areaA's resolve is refused with bm1's name.
3. A work order at stage 7 at branch 1: areaA confirms; bm1's later confirm is refused.
4. A quotation nominated on a branch-3 ticket by the maintenance manager → routed to the nearest covering approver above the maintenance manager (seeded: Ops).
5. A visit 1 / 3 days overdue → L1 to the covering area manager, L2 to Ops (the bell opens Visits/Info).
6. A branch with no area manager escalates straight to Ops.

### Behaviour changes to know (seeded positions)
- **Approvals are routed, not broadcast:** quotations/invoices requested by the maintenance manager notify only **Ops** (its parent), no longer QM too. Stage-8 «بانتظار الإغلاق» from a branch manager notifies only **Ops** (its parent). QM still sees, and can decide, everything in its decision inbox.
- Escalation notifications are new (to the managers of supervisors and branch managers: QM / Ops / CEO per the seeded tree).
- The employee form no longer assigns the branch manager — use the Branches screen.

### Files
New: `Domain/Entities/UserBranch.cs`, `Domain/Entities/Escalation.cs`, `WebApi/Services/OrgScopeService.cs`, `WebApi/Services/EscalationService.cs`, migration `20261009222929_AddUserBranchesAndEscalations` (+ snapshot), `sql/AddUserBranchesAndEscalations.sql`.
Changed: `NotificationEntityType`, `PositionConfiguration.cs` (2 configs), `ApplicationDbContext` + `IApplicationDbContext`, `Program.cs` (registrations), `BranchAccessService`, `PositionAssignmentService`, `Views/Employees/_PositionPicker.cshtml`, `EmployeesController`, `TicketsController`, `AuditsController`, `VisitsController`, `VisitListQuery`, `VisitGroupsController`, `TasksController`, `SidebarDataService`, `TicketHandlerService`, `BranchHomeService`, `WorkOrderService`, `WorkOrdersController`, `MaintenanceConfirmationsController`, `Models/TicketsViewModels.cs`, `Views/Tickets/Index.cshtml`, `Views/Positions/Hierarchy.cshtml`, `EntityLinks`, `NotificationBellViewComponent`, `SharedResource.en.resx` (+7 keys, 1 replaced).

**Build:** 0 errors; the only warnings are the known ImageSharp NU1902/NU1903. `has-pending-model-changes`: none. **Not verified:** the app was not run; the SQL was not applied anywhere; no browser test; the claims under real concurrency; escalation volume on real data.

## 2026-10-12 — Matrix: «بنطاق» vs «تشغيل/إيقاف» keys (built, NOT run)

**Request:** make the two kinds of permission look different in «مصفوفة الصلاحيات» (visual reference `docs/design/positions-permissions/02-permissions-matrix.png`, updated the same day).

**What was built**
- `PermissionCatalog`: new `enum PermissionKind { Scope = 0, Flag = 1 }`; `PermissionDefinition` gained `Kind` + `HintAr` (+ `IsFlag`). The hint says what the scope means FOR THAT KEY; English in `SharedResource.en.resx` (through `UiText.T`).
- **Rule used to pick the kind = what the code does, not the name:** a key is Scope only if its stored scope is read somewhere — `OrgScopeService.ScopeAsync`/`CoverageAsync` (ViewAnyVisit, ManageVisits, ViewTickets), the hierarchy resolver (`ActorBranchIdsAsync`/`BranchActorsAsync`/escalation: ResolveTickets, ConfirmMaintenanceWork, ViewBranchHome, ViewTickets, ManageVisits) or `BranchAccessService.BranchDataKeys` (broadest scope → branch set). **Never make a BranchDataKeys key a Flag**: Flag = stored All, which would give that position every branch.
- Kinds: **Scope (12)** SubmitVisits, ViewAnyVisit, ManageVisits, ViewTickets, CreateTickets, ResolveTickets, ValidateTickets, ViewMaintenance, ApproveMaintenanceSpend, ConfirmMaintenanceWork, ViewExecutiveDashboard, ViewBranchHome. **Flag (15)** ViewOwnDashboard, ManageTemplates, ToggleAuditRevisit, RevisitAnyVisit, DecideVisitGroups, ManageWorkOrders, ManageMaintenanceFinance, BackfillWorkOrders, ManageAssessments, TakeAssessments, ViewDashboard, ViewAdminHub, ManageCompanySettings, ViewQualityDashboard, ViewOperationsDashboard.
- Note: CreateTickets / ValidateTickets / SubmitVisits / ViewMaintenance / ApproveMaintenanceSpend / ViewExecutiveDashboard only act through the shared broadest-scope branch set (`CanAccessBranchAsync`), not a per-key check.
- `DefaultScope` returns All for Flag keys; `sql/SeedDefaultPositions.sql` VALUES updated to match (ViewOwnDashboard, TakeAssessments, ManageWorkOrders → All). New data fix `sql/NormalizeFlagPermissionScopes.sql` (after `SeedDefaultPositions.sql`, idempotent).
- `Views/Permissions/Index.cshtml`: two-line legend («تشغيل/إيقاف» ✓/—, «بنطاق» 5 chips); row = label + kind tag (success «بنطاق», info «تشغيل/إيقاف») + hint line; Flag cells = round toggle (filled `--rgb-info` + check / dashed empty), click toggles '' ↔ All only, aria-label «<permission> — <position>: عنده / مش عنده». A Flag cell with an old non-All row shows as «عنده».
- `PermissionsController.Save`: a Flag key with any scope other than All/null → the whole request is rejected («التغييرات المرسلة غير صالحة.»).

**Files:** `Domain/Permissions/PermissionCatalog.cs`, `WebApi/Controllers/PermissionsController.cs`, `WebApi/Models/PositionsViewModels.cs` (`MatrixRow.Kind/Hint`), `WebApi/Views/Permissions/Index.cshtml`, `Resources/SharedResource.en.resx`, `sql/SeedDefaultPositions.sql`, `sql/NormalizeFlagPermissionScopes.sql`, `docs/design/positions-permissions/README.md`.

**Build:** 0 errors; the only warnings are NuGet advisories for SixLabors.ImageSharp 3.1.12 (NU1902/NU1903), none from code.

**Not verified:** page not opened (app not run). **Applied 2026-10-12 to the local dev DB** (`localhostSQLEXPRESS` / `BranchAuditDb`): `NormalizeFlagPermissionScopes.sql` → 3 rows (Supervisor ViewOwnDashboard, BranchManager TakeAssessments, MaintenanceManager ManageWorkOrders → All); every non-All row left is a Scope key. Not applied to any shared/production DB. Other screens that list grants with `ScopeLabels` (positions page, add-employee summary) will show Flag keys as «الكل» — unchanged.

## 2026-10-12 — Fix: «محدش ماسك الصلاحية دي» showed on every matrix row

**Request:** the owner asked why the warning shows. **Cause:** the `data-nobody` span carries Tailwind `block` (`display: block`), which overrides the browser's `[hidden] { display: none }`, so the `hidden` attribute (server-side and from the JS `refresh()`) never hid it. Present since phase 3. **Fix:** `wwwroot/css/site.css` → `[data-nobody][hidden] { display: none; }` (same pattern as `[data-seg-row][hidden]`). No view/JS change. **Not verified** in a browser (needs a SystemAdmin login); the local DB has a holder for all 27 keys, so after the fix no row should show it.

## 2026-10-13 — Coffee Calibration keys (built, NOT run)

**Request:** policies ViewCalibrations (BranchManager, QualityManager), SubmitCalibrations (BranchManager), ManageCoffeeRecipes (QualityManager), "registered like the others".
**Built:** three new catalog keys in `PermissionCatalog` under a new group `PermissionGroup.Coffee` (= 5, «معايرة القهوة»): `ViewCalibrations` (Scope; seeded مدير فرع = Branches, مدير الجودة = All), `SubmitCalibrations` (Scope; مدير فرع = Branches), `ManageCoffeeRecipes` (Flag; مدير الجودة). Matching constants in `Policies.cs`; registration is automatic (catalog loop in `Program.cs`). The two Scope keys were added to `BranchAccessService.BranchDataKeys` (no seeded position's branch set changes). Grants for already-seeded positions: `DbSeeder` top-up list + the data step at the end of `sql/AddCoffeeCalibration.sql` (by `LegacyRole`). Catalog = 30 keys. Restart the app after the SQL (permission cache).
**Build:** 0 errors. **Not verified:** matrix page not opened with the new group; SQL not applied. Details: `coffee-calibration.md`.
