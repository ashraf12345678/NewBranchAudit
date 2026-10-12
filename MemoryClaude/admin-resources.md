# BranchAudit — Admin resources: Supervisors, Employees, Branches, Departments, SystemAdmin role

> Moved verbatim from the root CLAUDE.md on 2026-09-26 (original: MemoryClaude/CLAUDE.backup.md). Sections keep their original order and dates; later dated sections in other MemoryClaude files may supersede them — see the index in CLAUDE.md.

## Admin: Supervisors + branch assignment (2026-09-14, later same day)

Added the missing UI/controller layer for a relationship that already existed in the domain (`SupervisorBranch`) but had no way to be populated outside of manual seeding/DB edits. Requested as: an admin-side way to add Supervisors and link each one to the branch(es) they audit, one Supervisor → many Branches.

- **New Admin hub card**: "المشرفون" on `QualityManager/Admin.cshtml` (third card, alongside Branches and Questions), showing a live count of Supervisor-role users (`AdminViewModel.TotalSupervisors`, computed via `UserManager.GetUsersInRoleAsync`).
- **`QualityManagerController` now takes `UserManager<ApplicationUser>` as a constructor dependency** (same pattern `AccountController` already used for login), so it can create Identity users and manage role membership without a new Application-layer command.
- **New actions**:
  - `Supervisors()` (GET) — lists all Supervisor-role users with their currently-assigned branches (joined through `SupervisorBranches`) and an add-supervisor form (name, email, password, branch checkboxes).
  - `CreateSupervisor(fullName, email, password, branchIds[])` (POST) — creates the `ApplicationUser`, adds them to the `Supervisor` role, then inserts one `SupervisorBranch` row per selected branch. Identity user/password errors (weak password, duplicate email, etc. — password policy is `RequiredLength = 8` plus ASP.NET Identity's other defaults, set in `Infrastructure/DependencyInjection.cs`) are surfaced back into the same view via `ErrorMessages`, same pattern `CreateBranch`/`CreateQuestion` already use.
  - `EditSupervisorBranches(supervisorId)` (GET) + `UpdateSupervisorBranches(supervisorId, branchIds[])` (POST) — a checkbox list of all branches, pre-checked with the supervisor's current assignments; submitting diffs the selected set against the existing `SupervisorBranch` rows (adds missing, removes unchecked) instead of delete-and-reinsert-everything.
  - `ToggleSupervisorActive(supervisorId)` (POST) — flips `ApplicationUser.IsActive`. That field already existed and already gates login in `AccountController.Login`, but nothing in the UI could set it before this change.
- **Relationship stays modeled as the existing `SupervisorBranch` join table** (one row per Supervisor/Branch pairing, unique on `(SupervisorId, BranchId)`) rather than adding a `SupervisorId` FK column directly on `Branch`. Deliberate choice: reuses what's already there — `SupervisorController.SelectBranch` already reads through this same table to show a supervisor their branches — instead of introducing a second, conflicting way to express "which branches does this supervisor visit". **No new migration/schema change was needed.**
- **New views**: `Views/QualityManager/Supervisors.cshtml`, `Views/QualityManager/EditSupervisorBranches.cshtml` — same dark Tailwind styling as `Branches.cshtml` (breadcrumb back to Admin, error-list block, form card, table card). The per-supervisor branch pills reuse the existing `.badge-status`/`.status-open` CSS classes from `site.css` rather than adding new ones.
- **`_Layout.cshtml`**: the header's "Admin" button highlight condition now also matches the new action names (`Supervisors`, `CreateSupervisor`, `EditSupervisorBranches`, `UpdateSupervisorBranches`, `ToggleSupervisorActive`).
- **Not build-verified**, same caveat as the rest of this doc — done over the remote-device file bridge, no `dotnet build`/shell access on the dev machine. Before trusting this: confirm `UserManager<ApplicationUser>.GetUsersInRoleAsync`/`IsInRoleAsync` compile and resolve at runtime (they need `IUserRoleStore<ApplicationUser>`, which `AddEntityFrameworkStores<ApplicationDbContext>` already provides), and confirm the checkbox-array-to-`List<int> branchIds` model binding on `CreateSupervisor`/`UpdateSupervisorBranches` binds as expected — same binding shape MVC already uses for `CreateAudit`'s `List<AnswerInputModel> answers`, just simpler (a flat list of ints).

## Admin: Employees + branch-manager assignment (2026-09-15, later same day)

Requested as: an admin table listing every system user with their role and a way to create
a new one with any role, plus the ability to assign a branch manager to a branch right from
the branch-creation screen.

- **New resource `EmployeesController`** (`Controllers/EmployeesController.cs`), gated by a
  new `Policies.ManageEmployees` (QualityManager only, same pattern as every other admin
  policy). Deliberately broader than `SupervisorsController`, which only ever manages
  Supervisor-role users and their branch assignments — before this there was **no** admin UI
  at all for creating `BranchManager`/`QualityManager` accounts, only `Supervisor` accounts
  had one. Actions: `Index()` (GET — list + add-employee form), `Create(fullName, email,
  password, role)` (POST — `role` is parsed against `Domain.Enums.UserRole` with
  `Enum.TryParse`; an unrecognized role name is rejected with an error message rather than
  silently ignored or defaulted), `ToggleActive(employeeId)` (POST — generic version of
  `SupervisorsController.ToggleActive`, works for a user of any role). Branch assignment for
  a BranchManager is deliberately **not** done here — see `BranchesController` below;
  creating an employee never touches `ManagedBranchId`.
- **New view models** `Models/EmployeesViewModels.cs`: `EmployeesViewModel` (`Employees`,
  `RoleOptions` from `Enum.GetNames<UserRole>()`, `ErrorMessages`); `EmployeeRow` (`Id`,
  `FullName`, `Email`, `Role`, `IsActive`, `ManagedBranchName` — set only when the row's role
  is `BranchManager` and they have a `ManagedBranchId`), with a computed `RoleLabel` mapping
  the enum name to its Arabic label (`مشرف`/`مدير فرع`/`مدير جودة`) for display.
- **New view** `Views/Employees/Index.cshtml` — same dark Tailwind styling as
  `Supervisors/Index.cshtml` (create-form card + list table + inline activate/deactivate
  form per row); the role `<select>` on the create form is populated from
  `Model.RoleOptions` with a local Razor function mapping each enum name to its Arabic label.
- **`BranchesController.Create` gained an optional `managerUserId` parameter** — this is
  where branch-manager assignment actually happens, not on `EmployeesController`. If
  `managerUserId` is supplied, the controller validates the chosen user is actually in the
  `BranchManager` role and does **not** already have a `ManagedBranchId` set, then — after
  the branch itself is saved (needs the generated `Branch.Id` first) — sets that user's
  `ManagedBranchId` to the new branch's id and calls `UserManager.UpdateAsync`. An invalid
  selection (wrong role, or already managing another branch — which shouldn't be reachable
  through the UI's own dropdown, but is still checked server-side) surfaces as an
  `ErrorMessages` entry, same pattern as every other admin form in this app.
  `BranchesController` now also takes `UserManager<ApplicationUser>` as a constructor
  dependency, same as `SupervisorsController`/`EmployeesController`.
- **`Views/Branches/Index.cshtml`**: the create-branch form gained a "مدير الفرع" `<select>`,
  populated from `BranchesViewModel.AvailableManagers` — **only** BranchManager-role users
  with `ManagedBranchId == null`, i.e. genuinely unassigned. This means the form can only
  ever *assign* a manager, never silently steal one already managing another branch; there
  is deliberately no way from this screen to reassign or unassign an existing manager (see
  the caveat below). The branches table also gained a "مدير الفرع" column
  (`BranchListRow.ManagerName`, computed the same way `DashboardController.Index` already
  computes `BranchRow.BranchManagerName` — `GetUsersInRoleAsync(BranchManager)` grouped by
  `ManagedBranchId`, not per-row, to avoid N+1 queries). `BranchesViewModel.Branches` changed
  type from `List<Branch>` to `List<BranchListRow>` to carry `ManagerName` without a second
  query per row.
- **No schema change or migration was needed for any of this.**
  `ApplicationUser.ManagedBranchId` already existed (see "Domain model" above) with its FK
  already configured in `ApplicationUserConfiguration`
  (`HasOne<Branch>().WithMany().HasForeignKey(u => u.ManagedBranchId).OnDelete(DeleteBehavior.Restrict)`)
  — this work only added the UI/controller layer that populates and displays it. This
  mirrors exactly how the Supervisors admin screen (above) reused the pre-existing
  `SupervisorBranch` table instead of adding a new column: the underlying relationship
  already existed in the domain model, it just had no admin UI driving it yet.
- **Admin hub** (`Views/Dashboard/Admin.cshtml`) gained a fourth card, "الموظفون", showing
  `AdminViewModel.TotalEmployees` (`_userManager.Users.CountAsync()`, computed in
  `DashboardController.Admin()`). The grid changed from `md:grid-cols-3` to
  `md:grid-cols-2 xl:grid-cols-4` to fit four cards without a cramped third column at medium
  widths.
- **`_Layout.cshtml`**: `IsAdminArea()`'s controller list gained `"Employees"`.
- **`Authorization/Policies.cs` / `Program.cs`**: new `Policies.ManageEmployees` constant,
  registered against `UserRole.QualityManager` only, same as every other admin-facing
  policy.
- **Reassigning or unassigning an existing branch manager is out of scope for this work.**
  Once a BranchManager user is set as a branch's manager, the only way to change it right
  now is a direct DB edit — there's no "unassign"/"reassign" action anywhere, and
  `EmployeesController` never touches `ManagedBranchId` at all (this mirrors how
  `SupervisorsController` has no "delete a supervisor" action either, only deactivate). Flag
  if the team wants an edit/reassign screen later — it would most naturally live on
  `BranchesController` next to `Create`, or as its own small action, following the same
  diff-and-update pattern `SupervisorsController.EditBranches`/`UpdateBranches` already uses.
- **Not build-verified**, same standing caveat as every other entry in this doc — done over
  the remote-device file bridge (`mcp__remote-devices__device_bash` not available this
  session either), only file read/write. Before trusting this:
  1. `dotnet build`.
  2. Log in as QualityManager, go to Admin → الموظفون: create one employee of each role,
     confirm `RoleLabel` renders correctly for each.
  3. Admin → الفروع: confirm a freshly-created `BranchManager` employee appears in the
     "مدير الفرع" dropdown; create a branch while selecting them; confirm they then
     disappear from that dropdown (already assigned) and that the branches table now shows
     their name in the "مدير الفرع" column.
  4. Confirm the Home dashboard's existing "Branch Manager" column
     (`DashboardController.Index` → `BranchRow.BranchManagerName`) picks up a manager
     assigned this way with **no further code change** — it already reads the same
     `ManagedBranchId` field this work populates, which is the whole point of not adding a
     second, competing way to express the relationship.

## Branches: edit (name/code/address/city) + manager reassignment (2026-09-15, later same day)

**Request:** add an "Edit" action to the branches list, letting the branch name be updated and the branch manager be reassigned (or unassigned) after the fact — the gap flagged as deliberately out of scope in "Admin: Employees + branch-manager assignment" above, where `ManagedBranchId` could only ever be *set once* (on `BranchesController.Create`) and never changed again short of a direct DB edit.

**What was built**, all under `src/BranchAudit.WebApi/`, following the exact diff-and-update approach `SupervisorsController.EditBranches`/`UpdateBranches` already uses (as that earlier doc predicted this would):

- **`BranchesController`** gained `Edit(int id)` (GET) and `Update(int id, name, code?, address?, city?, managerUserId?)` (POST). `Update` loads the branch, re-validates `name` the same way `Create` does, updates `Name`/`Code`/`Address`/`City`, and reassigns the manager: it looks up whoever currently has `ManagedBranchId == branch.Id` (a plain `_userManager.Users.FirstOrDefaultAsync` query — there's still no FK on `Branch` itself), and if the posted `managerUserId` differs from that user's id, it validates the new pick the same way `Create` does (must be `BranchManager`-role) except the "not already managing a branch" check now allows the *same* branch too (`!newManager.ManagedBranchId.HasValue || newManager.ManagedBranchId == branch.Id`), then clears the old manager's `ManagedBranchId` and sets the new one's — both via `UserManager.UpdateAsync`, same pattern as everywhere else `ManagedBranchId` is touched. Posting an empty `managerUserId` unassigns the current manager instead of assigning anyone. Picking the same manager that's already assigned is a no-op (skips both the validation branch and the update).
- **New private `LoadBranchEditViewModelAsync(Branch)`** — like `LoadBranchesViewModelAsync` but its `AvailableManagers` list is `!ManagedBranchId.HasValue || ManagedBranchId == branch.Id` instead of just `!ManagedBranchId.HasValue`, so the edit form's dropdown doesn't drop the branch's own current manager from the list (Create's dropdown is unchanged — still unassigned-only, since there's nothing to "keep" on a not-yet-created branch).
- **`Models/BranchesViewModels.cs`** — new `BranchEditViewModel { BranchId, Name, Code, Address, City, CurrentManagerUserId, AvailableManagers, ErrorMessages }`.
- **New `Views/Branches/Edit.cshtml`** — same form layout/fields as the create form on `Branches/Index.cshtml`, pre-filled from the model, manager `<select>` pre-selected to `CurrentManagerUserId` (or the "-- بدون مدير --" option when null). Styled to match `Views/Supervisors/EditBranches.cshtml` (breadcrumb, card, cancel link back to the list).
- **`Views/Branches/Index.cshtml`** — table gained a "الإجراءات" column with a "تعديل" link (pencil icon) per row → `Branches/Edit/{id}`; the empty-state row's `colspan` bumped from `6` to `7` to match the new column count.

**Caveats:** built over the remote-device file bridge (no `dotnet build`/shell access from this session, same standing limitation as every other change in this file), and via `device_stage_files`/`device_commit_files` specifically since `device_bash` wasn't available this session either (only file read/write, no shell on the dev machine at all). **Not build-verified.** Before relying on this:
1. `dotnet build`.
2. As QualityManager, Admin → الفروع → تعديل on a branch with no manager: confirm the name/code/city/address fields are pre-filled, assign a manager, save, confirm the list shows the new manager and the Home dashboard's "Branch Manager" column/`BranchesOverview` cards pick it up automatically (same `ManagedBranchId` field, no further change needed there).
3. Edit that same branch again and switch to a *different* available manager: confirm the previously-assigned manager becomes available again in another branch's Create/Edit dropdown (their `ManagedBranchId` was cleared) and the new one shows up here instead.
4. Edit a branch and select "-- بدون مدير --" on a branch that has a manager: confirm the manager is unassigned (reappears in other dropdowns) and the branch's row shows "-" for مدير الفرع.
5. Confirm renaming a branch's `Name` doesn't touch any of `SupervisorBranch`, `Audit`, or `Ticket` rows tied to its `Id` — nothing in this change touches those tables, but worth a visual check on `Tickets/Branch` and `Visits/History` for that branch after a rename.

**Note (same day, next change below):** the very first attempt to commit this section to `CLAUDE.md` reported success from the file-bridge tool but did not actually persist — a later session found the file still ending at "Tickets: Assigned To" with no trace of this section. Re-committed here; if a future session finds this section missing *again*, don't assume it was never written — verify with a fresh read before redoing the work, and consider that something on the dev-machine side (editor auto-revert, a git operation, antivirus, etc.) may be reverting file-bridge writes to this specific file.

## Departments (teams) + ticket routing + policy broadening (2026-09-16, later the same day — previously undocumented)

**Found, not requested this pass**: this work is fully present in the code (dated 2026-09-16 in its own comments) but was never written up anywhere in this file — it happened the same day as, and right after, "Role-specific home dashboards" above, and the write-up for it was apparently never committed. Reconstructed here from the code itself on 2026-09-19 so the log isn't missing a chunk of real history. If anything below reads as inconsistent with the code, trust the code.

- **New `Department` entity** (teams a ticket can be routed to, e.g. "الصيانة"/"التشغيل") — small admin-managed list, same pattern as `TicketType`. Has at most one manager, expressed the same way a Branch's manager is: not a FK on `Department`, but `ApplicationUser.ManagedDepartmentId` pointing back at it. Employees can also just be a *member* of a department (`ApplicationUser.DepartmentId`) without managing it — informational only today.
- **New `DepartmentsController`** (`Index`/`Create`/`Edit`/`Update`, gated by new `Policies.ManageDepartments`, fullAdminRoles) — manager assignment follows the same diff-and-update pattern `BranchesController`/`SupervisorsController` already use, except a department's manager can be **any** role, not just BranchManager, since the point of a department is letting ticket resolution be handled by someone other than the ticket's branch manager.
- **`Ticket.AssignedToDepartmentId`** (nullable) — optional routing target, settable only through `TicketsController.Create`'s manual-ticket form (which gained a department picker + optional evidence photos this same pass). When a ticket has a department, only that department's manager may resolve it; a ticket with no department keeps the original rule (any BranchManager with access to that branch). This logic is centralized in `TicketsController.CanResolveTicket`, shared by `Index`/`Details` (to decide whether to show the "حل التذكرة" button) and `Resolve` (to enforce it server-side) so the button and the enforcement can never disagree.
- **`Policies.ResolveTickets` broadened** from BranchManager-only to BranchManager + Supervisor + fullAdminRoles at the role level — this only widens who can *attempt* the action; `CanResolveTicket` still decides per-ticket whether a given caller is the actual Handler (department manager, or branch manager with branch access).
- **`TicketsController.Index` gained `severity`/`openOnly` query-string filters** (so the Home dashboard's "التذاكر المفتوحة"/"تذاكر عالية الخطورة" stat boxes could eventually deep-link to a filtered list instead of the full unfiltered one — the gap flagged in the 2026-09-15 "clickable stat boxes" section). Also widened visibility: `Index`/`Details` now include tickets routed to a department the caller manages even outside their normal branch scope.
- **`_Layout.cshtml`** sidebar gained an "الأقسام" link (`Departments/Index`) in the admin block; `IsAdminArea()`'s controller list gained `"Departments"`.
- **No migration existed for any of this until 2026-09-18** — see the Migrations note in "Current state at a glance" above; `Department`/`ApplicationUser.DepartmentId`/`ManagedDepartmentId`/`Ticket.AssignedToDepartmentId` are all part of the `InitialCreate` migration generated then, not a dedicated migration of their own.

**Not build-verified** by this write-up (reconstructed from code, not from a session transcript) — same standing caveat as everything else in this file; verify by building and by walking through `Departments/Index` → assign a manager → create a department-routed ticket → confirm only that manager can resolve it.

## SystemAdmin role — narrowly-scoped admin-area role (2026-09-19)

**Requested as**: add a role whose only job is managing the admin area (Branches, Employees, Supervisors, Departments, Questions/Templates) — explicitly **not** QualityManager's other permissions (Dashboard/Home KPIs, ticket approval/validation, audit reports). Purely additive; QualityManager's own access was not to be touched.

- **`UserRole.SystemAdmin = 7`** added to the enum; seeded automatically like every other role (`DbSeeder`'s `Enum.GetNames<UserRole>()` loop needed no change) and appears automatically in `EmployeesController.Create`'s role dropdown (`EmployeesViewModel.RoleOptions` is the same `Enum.GetNames<UserRole>()` list) — only the Arabic label switches (`EmployeesViewModels.cs`'s `RoleLabel`, and the matching local function in `Views/Employees/Index.cshtml`) needed a new case ("مسؤول النظام").
- **New `Program.cs` local `adminAreaRoles` = `fullAdminRoles` + `SystemAdmin`.** Widened exactly 5 existing policies to it — `ManageBranches`, `ManageSupervisors`, `ManageEmployees`, `ManageTemplates`, `ManageDepartments` — the policies gating `BranchesController`/`SupervisorsController`/`EmployeesController`/`QuestionsController`+`TemplatesController`/`DepartmentsController` respectively. Every other policy in `Program.cs` was left untouched.
- **New `Policies.ViewAdminHub` (`adminAreaRoles`)**, gating only `DashboardController.Admin()` (the hub page). Deliberately **not** reused `ViewDashboard` for this — `ViewDashboard` also gates `InvoicesController`, and Invoices isn't one of SystemAdmin's 5 scoped resources, so widening `ViewDashboard` itself would have leaked Invoices access as a side effect. `ViewAdminHub` is a superset of `ViewDashboard`'s role list, so `fullAdminRoles` still reach `Admin()` exactly as before.
- **`AccountController.Login`**: SystemAdmin's post-login redirect goes straight to `Dashboard/Admin` — it's their only real landing page, since they never satisfy `Policies.ViewExecutiveDashboard` (which gates `Dashboard/Index`).
- **`_Layout.cshtml`**: new `IsSystemAdmin()`/`CanViewAdminHub()` Razor helpers (`CanViewAdminHub()` = `IsFullAdmin() || IsSystemAdmin()`, used to show the header's "Admin" button to SystemAdmin too). New sidebar block for SystemAdmin, structured the same way as the existing CEO block (its own self-contained `@if`, not folded into `IsFullAdmin()`'s block) — renders **only** 5 links (الفروع/الموظفون/المشرفون/الأقسام/الأسئلة والقوالب), deliberately omitting Home/Tickets (inside `IsFullAdmin()`'s block, never reached) and Invoices/ScheduledVisits (not part of SystemAdmin's scope even though they're admin-area-adjacent). The admin hub itself ("الرئيسية" sub-link) was also deliberately left out of the sidebar per the request's literal "no Home/Dashboard link" — SystemAdmin reaches the hub via the header's Admin button instead. Role badge text gained a SystemAdmin case ("مسؤول النظام").
- **`BranchAccessService` needed no change** — `IsFullAccessRole` doesn't include SystemAdmin, and SystemAdmin isn't BranchManager/Supervisor either, so `GetAccessibleBranchIdsAsync()` safely falls through to an empty set (zero branch access) as a defense-in-depth default, in case SystemAdmin ever reaches a branch-scoped action it isn't supposed to.
- **QualityManager access traced, confirmed unchanged**: every policy QualityManager had before either wasn't touched, or was widened by *adding* SystemAdmin on top of the existing `fullAdminRoles` list (QualityManager stays a member of every widened policy). The only action whose gating attribute changed at all is `Admin()` (`ViewDashboard` → `ViewAdminHub`), and QualityManager is in both role sets, so nothing changes for them there either.
- **Build verified**: `dotnet build` — 0 warnings, 0 errors.

**Files changed**: `Domain/Enums/UserRole.cs`, `WebApi/Authorization/Policies.cs`, `WebApi/Program.cs`, `WebApi/Controllers/DashboardController.cs`, `WebApi/Controllers/AccountController.cs`, `WebApi/Models/EmployeesViewModels.cs`, `WebApi/Views/Employees/Index.cshtml`, `WebApi/Views/Shared/_Layout.cshtml`. No entity/schema change, no new migration needed (roles are Identity rows seeded at startup, not a migrated domain table).

**Not yet done / flagged**: no smoke test was run against a real running app (build success only) — log in as a seeded SystemAdmin and click through all 5 sidebar links plus the header Admin button before fully trusting this. `EmployeesController`'s class doc comment still says "assigns one of the three UserRole roles" — a pre-existing stale comment (already wrong before this change, since OperationsManager/MaintenanceManager/CEO existed) that was not fixed as part of this pass since it's a comment-only nit outside this task's scope.

## Employee edit (name/email/phone/password) + department auto-assignment by role (2026-09-19, later the same day)

**Requested as** (three related asks in sequence): "need to make edit user data and aslo add phone number"; "also add password to edit page password and confirm password"; "need to make department auto selected by role ... and cant change by user."

- **`ApplicationUser.PhoneNumber`** (already an `IdentityUser` base field, just never exposed in this app's UI before) is now settable on both `EmployeesController.Create` and the new `Edit`/`Update`.
- **`EmployeesController.Edit`/`Update`** — FullName/Email/PhoneNumber, plus an *optional* password reset (leaving both password fields blank keeps the current password; filling them in runs the standard `GeneratePasswordResetTokenAsync`/`ResetPasswordAsync` flow, so the same `IPasswordValidator` rules apply as at creation — not a direct hash overwrite). Changing the email also updates the username via `SetEmailAsync`/`SetUserNameAsync` so login-by-email keeps working. Role is deliberately **not** editable here (matches `SupervisorsController`/`BranchesController`'s existing "no reassignment" boundary — reassigning a role has knock-on effects on `ManagedBranchId`/`ManagedDepartmentId`/`SupervisorBranch` rows this pass didn't scope).
- **New `RoleDepartmentMapping` static class** (`WebApi/Services/`) — the single source of truth for role→department: `Supervisor`→"الجودة", `QualityManager`→"الجودة", `BranchManager`→"التشغيل", `OperationsManager`→"التشغيل", `MaintenanceManager`→"الصيانة", `CEO`/`SystemAdmin`→none. `GetOrCreateDepartmentIdAsync` auto-creates a missing department (plain, active, no manager) the first time it's needed, so this works without a QualityManager pre-seeding the three department names by hand.
- **`EmployeesController.Create`** now calls this mapping instead of taking a manual department parameter — the old inline "SetDepartment" action/dropdown was **removed entirely** (not disabled), same "a control over something no longer meaningfully editable is actively misleading" reasoning already applied elsewhere in this app (`SupervisorsController.EditBranches`).
- **`DbSeeder` gained a `SyncEmployeeDepartmentsAsync` step**, run on every startup — idempotently backfills `DepartmentId` for any employee created *before* this rule existed (matches them by role via the same `RoleDepartmentMapping`). SQL also hand-exported to `sql/SyncEmployeeDepartmentsByRole.sql` for direct application against a database that doesn't go through this app's own startup path.
- **No schema change / no migration needed** for the department-assignment logic itself — `ApplicationUser.DepartmentId` already existed (2026-09-16); this only changed who/what sets it. `PhoneNumber` needed no migration either — it's a base `IdentityUser` column that already existed in the `AspNetUsers` table.
- **Build verified**: `dotnet build` — 0 warnings, 0 errors.

**Files changed**: `WebApi/Controllers/EmployeesController.cs`, `WebApi/Models/EmployeesViewModels.cs`, `WebApi/Views/Employees/Index.cshtml`, `WebApi/Views/Employees/Edit.cshtml` (new), `WebApi/Services/RoleDepartmentMapping.cs` (new), `WebApi/Persistence/DbSeeder.cs`.

**Not yet done / flagged**: no smoke test against a running app (build success only). Before relying on this: create one employee per role, confirm each lands in the right auto-created department (and CEO/SystemAdmin get none); edit an employee's email and confirm they can still log in with the new one; leave password fields blank on `Edit` and confirm the old password still works; fill them in and confirm the new one does.

## Branch delete (soft) (2026-09-19, later the same day)

`Branch.IsActive` already existed → **no schema change, no migration**. `BranchesController.Delete` (GET confirmation page with audit / open-ticket / pending-visit counts + manager name) and `DeleteConfirmed` (POST) set `IsActive=false` and **release the branch's manager** (`ManagedBranchId = null`, so they can be reassigned). `Branches/Index` now lists active branches only and has a "حذف" link. Admin hub `TotalBranches` and `UnassignedBranchesCount` now count active branches only; `VisitsController.Edit` keeps a pending visit's own (deleted) branch in its dropdown. Audits/tickets keep the branch name; **pending visits and open tickets are not cancelled** (only reported on the confirm page) — open question for the user. Note: a BranchManager whose branch was deleted has no `ManagedBranchId` and sees the "no branch assigned" empty state.

## Company logo upload for the audit report (2026-09-26)

**Requested as**: a single company-wide logo (not per-branch), uploaded from the Admin hub, replacing the "شعار الشركة" placeholder in the report header (live page + PDF), constrained so it never looks stretched; PNG/JPG/SVG, max 2MB; placeholder stays when no logo is set.

- **Storage**: no settings table existed → new `CompanySettings` entity (`BaseEntity` + `LogoUrl`), single row created lazily; migration `AddCompanySettings` (SQL in `sql/AddCompanySettings.sql`). Files go through the existing `IFileStorageService` (so they land in `wwwroot/uploads/audit-attachments/` with a GUID name, same folder as photos). Removing/replacing a logo does **not** delete the old file (`IFileStorageService` has no delete).
- **`Services/CompanyLogoService.cs`** (`ICompanyLogoService`, scoped): `SaveLogoAsync` validates and normalizes; `GetLogoAsync(includeContent)` returns URL + PNG bytes or SVG text (null if unset or file missing → placeholder); `RemoveLogoAsync` nulls `LogoUrl`.
  - **Raster (PNG/JPG)**: content checked with `Image.IdentifyAsync` (a renamed non-image is rejected), max 8000×8000 source (decompression-bomb guard), `AutoOrient`, then **fit-contain** (`ResizeMode.Pad`, transparent padding) to a **512×512 PNG** — never cropped, never stretched; a wide/tall logo is letterboxed. Chosen over center-crop because cropping cuts logo text.
  - **SVG**: stored as uploaded after a safety check (XML with DTD prohibited, `<svg>` root **with `viewBox`** required, no `script`/`foreignObject`, no `on*` attributes, no `javascript:`, no external `href`). Both renderers fit-contain it.
- **Report slot**: square. PDF: 20×20mm tile, white background, 0.3mm border, 1.5mm inset → image area 17×17mm, `FitArea()` (`AuditPdfService.Logo`). Live page: `.rb-logo` 3.2rem (51.2px) square; with a logo `.rb-logo-img` = white tile, 1px border, 0.25rem padding, `<img>` `object-fit: contain` (~41×41px). No logo → the original green placeholder in both. `ReportData` gained `LogoUrl`/`LogoPng`/`LogoSvg`, filled in `AuditPdfService.BuildReportDataAsync`.
- **Admin UI**: "شعار الشركة" section at the bottom of `Views/Dashboard/Admin.cshtml`, shown only when the user passes `ManageCompanySettings` (QualityManager only). Square preview (current logo or placeholder), file input with a client-side live preview + 2MB check, save button, remove button. Posts to `CompanySettingsController.UploadLogo`/`RemoveLogo` (`[RequestSizeLimit]` 2.5MB), toasts via TempData.
- **Verified** (local app + headless Edge, test data removed afterwards): fake `.png` (text), SVG with `<script>`, and a >2MB file are rejected with Arabic toasts; an 800×300 PNG with a perfect circle is stored as 512×512 and shows letterboxed, circle still round, in the admin preview, the live report (slot 51×51px, img 41×41px, `object-fit: contain`) and PDF page 1 (rendered with pdf.js); a 400×150 SVG likewise in web + PDF; after RemoveLogo both show the placeholder again. `dotnet build` 0/0. PDF page count unchanged.
- **Not done / flagged**: SVG text inside a logo may not render in the PDF (QuestPDF SVG text doesn't use the app's fonts — convert text to paths); old logo files are orphaned on replace/remove; policy is QualityManager-only (see `current-state.md`).

### Follow-up: logo bigger and round (2026-09-26, later)

User feedback ("خليها كبيره كده شويه وواخده مكان كله كدوره"): the logo should be larger and fill its whole slot as a circle (no white frame/inset). Now:
- **Live report**: `.rb-logo.rb-logo-img` = 5.5rem (88px) circle (4.5rem/72px under 768px), `object-fit: cover`, 2px `--rb-line` border + soft shadow, white behind transparent parts. At 375px the header wraps and the logo sits on its own line under the title (header already had `flex-wrap`).
- **PDF**: round 28mm slot (`AuditPdfService.LogoWithImageMm`; the no-logo placeholder stays a 20mm rounded square). `Layers`: white disc, the logo image (primary layer, `FitArea`), and a 0.4mm round border. QuestPDF doesn't clip images to `CornerRadius`, so `CompanyLogoService.GetLogoAsync(includeContent: true)` (PDF only) returns an already **circle-clipped copy**: PNG → center-cropped to square + alpha mask with a 1px anti-aliased edge (`CircleClipPngAsync`); SVG → wrapped in a 100×100 SVG with a circle `clipPath`, original scaled with `preserveAspectRatio="xMidYMid slice"` (`CircleClipSvg`, falls back to the unclipped SVG on parse errors). The stored file is unchanged.
- **Admin preview**: same round, cover look; help text now says the logo shows in a circle and edge content may be cut.
- **Trade-off**: cover-in-a-circle cuts the square's corners — fine for logos with a colored background and centered mark (like the uploaded WACAFE logo), but a wide logo stored with transparent padding shows as a small mark in a white circle.
- **Verified** with the user's real uploaded logo: web 88×88 / 72×72, `border-radius: 50%`, `object-fit: cover`; PDF page 1 header shows the round logo; page counts unchanged (audit 11 = 2, audit 14 = 3); `dotnet build` 0/0.

## 2026-10-06 — MaintenanceManager loses QualityManager-level rights (security fix)

**Request:** MaintenanceManager had QM-level admin rights, including approving/reopening any ticket. Remove it from every policy that isn't about maintenance work. Don't touch other roles, no DB change, and keep the build clean. This is part of the maintenance-module planning (`maintenance-module-plan.md`).

**What was built:**
- `Program.cs`: `fullAdminRoles` = QualityManager + OperationsManager. MaintenanceManager is added explicitly (`maintenanceManagerRole`) only to `ViewTickets` and `ResolveTickets`, which its existing work needs: it manages the department maintenance tickets are routed to, and `CanResolveTicket` still decides per ticket. `adminAreaRoles` follows `fullAdminRoles`, so SystemAdmin/QM/Ops are unchanged.
- `BranchAccessService.IsFullAccessRole`: MaintenanceManager removed → an empty branch set. `TicketsController.Index/Details/Resolve` already let a department manager reach the department's routed tickets without branch access, so MaintenanceManager now sees **only tickets routed to its department**. It no longer sees every branch's tickets.
- `RoleLandingPage`: MaintenanceManager → `Tickets/Index`, because `Dashboard/Index` would be AccessDenied.
- `_Layout.cshtml`: `IsFullAdmin()` = QM/Ops; new MaintenanceManager sidebar block (التذاكر, المهام).
- `Tickets/Index` + `Tickets/Details`: `canValidate` no longer includes MaintenanceManager. The Index actions column still shows for MaintenanceManager (per-row «حل التذكرة»).
- `SidebarDataService`: the open-tickets badge also counts tickets routed to the user's managed department, i.e. the same rows `Tickets/Index` lists. This only changes the badge number, for users with a restricted branch scope who manage a department.
- `Policies.cs`: comments only.

**Policies MaintenanceManager lost:** `ValidateTickets`, `ViewAnyVisit`, `ManageVisits`, `ManageBranches`, `ManageSupervisors`, `ManageEmployees`, `ManageTemplates`, `ManageDepartments`, `ViewDashboard` (incl. `InvoicesController`), `ViewAdminHub`, `ViewExecutiveDashboard`, `ManageAssessments`. **Kept:** `ViewTickets`, `ResolveTickets`. Non-policy abilities it keeps: being a department manager (Tasks create/sent, notifications), «مهامي».

**Files:** `WebApi/Program.cs`, `WebApi/Services/BranchAccessService.cs`, `WebApi/Services/RoleLandingPage.cs`, `WebApi/Services/SidebarDataService.cs`, `WebApi/Views/Shared/_Layout.cshtml`, `WebApi/Views/Tickets/Index.cshtml`, `WebApi/Views/Tickets/Details.cshtml`, `WebApi/Authorization/Policies.cs` (comments).

**Build:** `dotnet build BranchAudit.sln` 0 warnings / 0 errors. No schema change, no migration.

**Not verified:** nothing was run. `appsettings.json` points at production, and no local DB copy was available this session. Before deploying, check on a DB copy:
1. A MaintenanceManager login lands on Tickets and sees only its department's routed tickets.
2. It can still resolve one.
3. A POST to `Tickets/Approve`/`Reopen`, and a GET of `Dashboard/Index`, `Visits`, `Invoices`, `Dashboard/Admin`, `Employees` and `AssessmentQuestions`, all → AccessDenied.
4. QM/Ops/CEO/SystemAdmin are unchanged.
5. **Data prerequisite:** the MaintenanceManager user must be the `ManagedDepartmentId` of the department maintenance tickets are routed to. Otherwise it now sees no tickets at all, where before it saw every ticket.

`Views/Dashboard/Index.cshtml`'s `isMaintenance` code is now unreachable and was left in place (stale item 29 in `current-state.md`).

## 2026-10-07 — Departments: «دور القسم في النظام» flags replace every lookup by name

**Request:** remove all dependency on department names. Add a «قسم صيانة» choice to Departments create/edit (ManageDepartments), one department per flag; replace every find/create-by-name (role → «الجودة»/«التشغيل»/«الصيانة») with flags; warn when no active maintenance department exists.

**Built:** `Department.IsOperations`/`IsQuality` next to `IsMaintenance`, edited as one radio group «دور القسم في النظام» (عادي / قسم صيانة / قسم تشغيل / قسم جودة) on Create/Edit. At most one department per flag (filtered unique indexes) and one flag per department (CHECK). A save that would give a flag to a second department is **rejected** with a message naming the current holder — never moved automatically. Saving an active flagged department re-points the members of the matching roles (`DepartmentId`); the manager (`ManagedDepartmentId`) is only ever changed through «مدير القسم». `RoleDepartmentMapping` now resolves role → flag → the single active flagged department and **never creates a department**; with none flagged, `EmployeesController` Create/Update save the employee without a department and show a warning toast, and `DbSeeder` leaves the user unchanged. Departments/Index shows a warning banner from `IDepartmentSetupService` (no active «قسم صيانة» / no manager on it / a MaintenanceManager on an unflagged department / no «قسم تشغيل» / no «قسم جودة») and a role badge per row. Full list of before/after places and the migration: `maintenance-module-plan.md` → "2026-10-07 — Bug: ticket routed to maintenance got no work order".

**Files:** `Controllers/DepartmentsController.cs`, `Controllers/EmployeesController.cs`, `Services/RoleDepartmentMapping.cs`, `Services/DepartmentSetupService.cs` (new), `Models/DepartmentsViewModels.cs`, `Views/Departments/Index.cshtml`, `Edit.cshtml`, `_SystemRolePicker.cshtml` (new), `Persistence/DbSeeder.cs`, `sql/SyncEmployeeDepartmentsByRole.sql`, Domain/Infrastructure + migration `AddDepartmentSystemFlags`.

**Build:** 0/0. **Not verified:** not run; migration not applied anywhere. Supersedes the 2026-09-19 "find-or-create by name" description (stale item 33 in `current-state.md`).

## 2026-10-07 — MaintenanceManager loses ViewTickets + ResolveTickets

Follow-up to the 2026-10-06 security fix: the MaintenanceManager now has **no** ticket policies — it works only through work orders. Policies before/after, the links and notifications that were redirected, and the «مهامي» card: `notifications-tasks.md` → "2026-10-07 — MaintenanceManager: no tickets at all". The 2026-10-06 section above (ViewTickets + ResolveTickets kept) is stale (current-state.md item 36). Build 0/0; not run.

## 2026-10-09 — «إضافة موظف» redesigned as its own page

**Request:** make the add-user page more professional.

**What was built**
- New `GET Employees/Create` → `Views/Employees/Create.cshtml`, same `ManageEmployees` policy (class-level). The POST `Employees/Create`, its field names (`fullName`, `email`, `phoneNumber`, `role`, `accessMode`, `password`) and its rules are unchanged.
  - Validation and Identity errors now re-render **Create** with the values filled back in (never the password).
  - Success still lands on **Index** with the «تم إنشاء الحساب» modal (`AccessResultViewAsync`), so a temporary password is still never stored.
- The page has three numbered sections plus a sticky summary:
  1. البيانات الأساسية: name, email, phone (input icons; email/phone LTR).
  2. الدور والصلاحيات: role **cards** (radio `name="role"`) with an icon, a one-line description of what the role does, and the department it will get. The department comes from `LoadCreateViewModelAsync`, which calls `RoleDepartmentMapping.ResolveAsync` for each role. When no flagged department is active, the card warns «مفيش «قسم …» محدد — هيتحفظ من غير قسم». Picking مدير فرع shows a note that the branch is assigned from the Branches screen.
  3. طريقة الدخول: invite link / temporary password, same logic as 2026-10-02.

  The summary panel (avatar initials, name, email, role, department, phone, sign-in mode, «بعد الحفظ» notes) updates live. The submit button is disabled while posting, to prevent double accounts. The default role is Supervisor, like the old dropdown's first option.
- `Employees/Index`: the inline form, its script and the unused `RoleLabel` are removed. The header now shows title, «N موظف · N نشط» and an «إضافة موظف» button. The result modal and the list are unchanged. The «صفحة الموظفين» link on `Supervisors/Index` now points to `Employees/Create`.
- `EmployeesViewModel.RoleDepartments` + `RoleDepartmentPreview` record (Create page only). English strings are in `SharedResource.en.resx`.

**Files:** `EmployeesController.cs`, `Models/EmployeesViewModels.cs`, `Views/Employees/Create.cshtml` (new), `Views/Employees/Index.cshtml`, `Views/Supervisors/Index.cshtml`, `Resources/SharedResource.en.resx`.

**Build:** 0 errors, 0 compiler warnings. **Not run.** Not checked: the layout on desktop/mobile in light/dark, the `group-has-[:checked]` card states with the Tailwind CDN, the live preview JS, the English UI, or a real create (invite and temp password) plus the error re-render.

## 2026-10-09 (later) — «إضافة موظف»: pick the department first, then its roles

**Request:** every department is linked to roles. When adding a user, pick the department first, then choose from that department's roles. **User's decision:** the link is **fixed by department type** (no new table, not editable).

**What was built** (no migration, no server rule change)
- The add page now has 4 steps: البيانات الأساسية → **القسم** → **الدور والصلاحيات** → طريقة الدخول.
- Step 2 shows one card per department type, from `EmployeesController.LoadCreateViewModelAsync` → `EmployeesViewModel.DepartmentGroups` (`DepartmentRoleGroup`):
  - Quality → مشرف, مدير جودة
  - Operations → مدير فرع, مدير التشغيل
  - Maintenance → مدير الصيانة
  - «بدون قسم — الإدارة العليا» → الرئيس التنفيذي, مسؤول النظام

  The roles come from `RoleDepartmentMapping.RolesFor` / `SystemRoleFor`, the same mapping the server uses to save the department. Each card shows the active flagged department's name, or the type label plus a warning when none is flagged (the employee is saved without a department, as before).
- Step 3 shows only that group's role cards. Hidden cards' radios are disabled, so they never post. Switching department selects the group's first role when the current one isn't in it. The summary panel shows the department name. The default is Supervisor, so the Quality group opens first.
- Only `role` is posted (`departmentGroup` is UI-only and not bound). The server derives `DepartmentId` from the role exactly as before, so the page can't produce a role/department mismatch.
- Regular (unflagged) departments don't appear: no role maps to them.

**Files:** `EmployeesController.cs` (`LoadCreateViewModelAsync`), `Models/EmployeesViewModels.cs` (`DepartmentGroups`, `DepartmentRoleGroup`; replaces the earlier `RoleDepartments`/`RoleDepartmentPreview`), `Views/Employees/Create.cshtml`, `SharedResource.en.resx`.

**Build:** 0 errors, 0 compiler warnings. **Not run.**

## 2026-10-09 (later) — SystemAdmin can only be given/removed directly in the database

**Request:** remove «مسؤول النظام» from the choices; only the owner grants it, directly in the DB.

**What was built**
- `EmployeesController.AssignableRoles` (every `UserRole` except SystemAdmin) feeds every `RoleOptions`, and `IsAssignable` filters the Create page's «بدون قسم» group (now only الرئيس التنفيذي).
- **Server-side:** `Create` refuses role SystemAdmin, and `RoleChangeRefusalAsync` (Update) refuses changing **to** SystemAdmin and changing **away from** it. All three give «دور «مسؤول النظام» مش بيتدي ولا بيتشال من هنا.»
- `Edit.cshtml`: for a SystemAdmin the role dropdown is disabled and shows only that role, with the same note. For anyone else, SystemAdmin isn't in the list.
- `AddToRoleAsync` exists only in `EmployeesController` (both paths guarded) and the seeders (QualityManager / dev demo), so there's no other UI path.
- Not changed: a QM/SystemAdmin can still deactivate, reset or unlock a SystemAdmin account from the list (not requested).

**Granting it in the DB** (one role per user in this app; SystemAdmin has no department):
```sql
BEGIN TRAN;
DECLARE @u nvarchar(450) = (SELECT Id FROM AspNetUsers WHERE Email = N'someone@example.com');
DELETE FROM AspNetUserRoles WHERE UserId = @u;
INSERT INTO AspNetUserRoles (UserId, RoleId) SELECT @u, Id FROM AspNetRoles WHERE Name = N'SystemAdmin';
UPDATE AspNetUsers SET DepartmentId = NULL, ManagedDepartmentId = NULL, SecurityStamp = NEWID() WHERE Id = @u; -- NEWID: forces a fresh sign-in
COMMIT;
```

**Files:** `EmployeesController.cs`, `Views/Employees/Edit.cshtml`, `SharedResource.en.resx`. **Build:** 0 errors, 0 compiler warnings. **Not run.**

## 2026-10-09 (later) — Fix: all role cards showed whatever department was picked

**Cause:** the role cards are `<label class="… flex …" hidden>`. Tailwind's `.flex` (a utility, loaded after preflight's `[hidden]{display:none}`, same specificity) wins, so `hidden` did nothing. The cards of other departments stayed visible, though their radios were disabled. The same applied to the «مدير فرع» branch note (`alert-box`).
**Fix:** `Views/Employees/Create.cshtml` gets a scoped `<style>#employee-create-form [hidden]{display:none!important}</style>`. **Watch for this anywhere `hidden` sits on an element with a display utility (`flex`, `grid`, `block`).** Build 0/0; not run.

## 2026-10-09 (later) — «تعديل بيانات الموظف» redesigned like «إضافة موظف»

**What was built**
- New shared partial `Views/Employees/_DepartmentRolePicker.cshtml` (`DepartmentRolePickerModel`) holds the department step → role step, with its own JS. Both Create and Edit use it, and Create's copy of that markup and JS was removed.
  - It raises `rolepicker:change` (bubbles, `{ role, roleLabel, groupName }`), which each page uses for its summary panel.
  - Locked mode renders a read-only card, the reason, and **no inputs**. An empty `role` on Update means "keep".
- Role labels, icons and descriptions moved to `Models/EmployeesViewModels.cs` → `EmployeeRoleInfo.Meta`, used by both pages. The department groups are built by `EmployeesController.BuildDepartmentGroupsAsync` (shared by Create and Edit).
- **Edit page** (`Views/Employees/Edit.cshtml`):
  - A header card: initials, name, email, current role, department, «مدير فرع «X»», active/inactive, لم يفعّل / لازم يغيّر كلمة السر / مقفول.
  - Step 1: name, email, phone.
  - Steps 2–3: the picker, opened on the current role (marked «الحالي»), with a warning when a different role is picked.
  - A sticky «ملخص التعديل»: role and department, old → new.
  - The «الدخول وكلمة السر» card is its own section (SendLink / SetTemporaryPassword are still separate forms, never nested).
  - Scoped `#employee-edit-page [hidden]{display:none!important}`.
- **Locked role** (`EmployeeEditViewModel.RoleLockedReason`, built in `BuildEditViewModelAsync`): own account, SystemAdmin (DB-only), or a branch's manager. These are the same blocks `RoleChangeRefusalAsync` enforces on save. The last-active-QM rule is still checked only on save.
- `EmployeeEditViewModel` gained `DepartmentGroups`, `CurrentRole`, `IsActive`, `MustChangePassword`, `IsLockedOut`, `ManagedBranchName`, `DepartmentName`, `RoleLockedReason`. No route, field-name or POST change.

**Files:** `EmployeesController.cs`, `Models/EmployeesViewModels.cs`, `Views/Employees/_DepartmentRolePicker.cshtml` (new), `Create.cshtml`, `Edit.cshtml`, `SharedResource.en.resx`. **Build:** 0 errors, 0 compiler warnings. **Not run.**

## 2026-10-09 — Phase 0: organization administration is SystemAdmin only (positions plan)

**Request:** phase 0 of the positions & permissions plan (`permissions.md`). Managing departments, employees, supervisor accounts, ticket types (incl. «نوع صيانة») and branches (incl. branch-manager assignment) is SystemAdmin only. QualityManager (and every other non-SystemAdmin role) loses it. QM keeps templates + questions and everything else.

**Built (policy registrations only, no role checks added anywhere):**
- `Program.cs`: `ManageBranches`, `ManageSupervisors`, `ManageEmployees`, `ManageDepartments` → `RequireRole(SystemAdmin)` (were `adminAreaRoles` = QM + Ops + SystemAdmin).
- **Split:** `ManageTemplates` also gated `TicketTypesController`. New policy `ManageTicketTypes` (SystemAdmin only) now gates `TicketTypesController`; `ManageTemplates` stays `adminAreaRoles` for Questions + Templates (SystemAdmin keeps templates too — unchanged, not part of the request).
- `Dashboard/Admin`: every card is now shown only when its page's policy allows (it used to show all cards to anyone reaching the hub). The «فروع بدون مدير» warning needs `ManageBranches`. The Invoices card now needs `ViewDashboard` (it was shown to SystemAdmin, who got a 403).
- Sidebar: the «أنواع التذاكر» item uses `ManageTicketTypes` (the other admin items already followed their policies).
- `Questions/Index`: the «إدارة أنواع التذاكر» link only for `ManageTicketTypes`.
- Texts that told users to ask the Quality Manager now say «مسؤول النظام»: maintenance home departments warning, BranchHome «لربط حسابك بفرع», the two Tickets/Create «لا يوجد فرع مرتبط بحسابك» toasts (+ 3 English keys).
- Untouched: branch/ticket-type PICKERS on visits, tickets, dashboards; `ViewAdminHub` (QM still opens the hub for templates, invoices, logo, revisit switch).

**What QualityManager AND OperationsManager lost (direct URLs → AccessDenied):**
- `Branches`: Index, Create, Edit, Update, Delete, DeleteConfirmed (incl. branch-manager assignment).
- `Employees`: Index, Create (GET/POST), Edit, Update, SendLink, SetTemporaryPassword, Unlock, ToggleActive.
- `Supervisors`: Index, ToggleActive.
- `Departments`: Index, Create, Edit, Update.
- `TicketTypes`: Index, Create, Update, ToggleActive, ToggleMaintenance.
- Their sidebar items, Admin-hub cards, the Ops-home / maintenance-home shortcut links to Employees/Departments (already policy-checked) and the Questions page link to ticket types.

**Files:** `Authorization/Policies.cs`, `Program.cs`, `Controllers/TicketTypesController.cs`, `Controllers/TicketsController.cs` (2 toast texts), `Services/SidebarNavigation.cs`, `Views/Dashboard/Admin.cshtml`, `Views/Dashboard/BranchHome.cshtml`, `Views/Questions/Index.cshtml`, `Views/MaintenanceHome/Index.cshtml`, `Resources/SharedResource.en.resx`. No migration, no SQL.

**Build:** 0 errors, 0 code warnings (only the NuGet ImageSharp advisories). **Not run.**

**Smoke test:**
1. QM: the sidebar has no الفروع / الموظفون / المشرفون / الأقسام / أنواع التذاكر; Dashboard/Admin shows only الأسئلة والقوالب + الفواتير + logo/watermark + revisit cards; Questions page has no ticket-types link. Open `/Branches`, `/Employees`, `/Employees/Create`, `/Supervisors`, `/Departments`, `/TicketTypes` → AccessDenied; a crafted POST (e.g. `TicketTypes/ToggleMaintenance`) → AccessDenied.
2. Ops: same as QM; the Ops home has no links to employees/departments.
3. SystemAdmin: all five pages + their actions work; Dashboard/Admin shows those cards (+ templates), no Invoices card; still no dashboard/tickets/visits/reports.
4. QM still: schedules visits (branch picker lists branches), creates tickets with the branch picker, edits questions/templates, approves maintenance spend, toggles revisit.
5. A branch manager with no branch sees «تواصل مع مسؤول النظام…».


## 2026-10-09 — Phase 1: positions + permission-based policies (positions plan)

**Request:** phase 1 of the positions plan — permission catalog, `Position` / `PositionPermission` / `ApplicationUser.PositionId`, every named policy = "the user's position holds key X", default positions seeded to equal today's roles, ZERO behaviour change. Full design, seeded matrix, hierarchy, parity result and the remaining role-name dependency list: `permissions.md` → "Phase 1".

**Admin-area effects:** `EmployeesController.Create` stores the picked role's seeded position (`PositionId`, via `Services/RolePositions` — by `Position.LegacyRole`, never by name); `Update` changes it with the role and invalidates the user's cached permissions. The screens are unchanged (still a role picker) until phase 3. `DbSeeder.SeedDefaultPositionsAsync` = `sql/SeedDefaultPositions.sql` (DbSeeder is not called at startup).

**Files:** Domain: `Enums/PermissionScope.cs`, `Permissions/PermissionCatalog.cs`, `Permissions/DefaultPositions.cs`, `Entities/Position.cs`, `Entities/PositionPermission.cs` (all new). Application: `Common/Interfaces/IApplicationDbContext.cs`. Infrastructure: `Identity/ApplicationUser.cs`, `Persistence/ApplicationDbContext.cs`, `Persistence/Configurations/PositionConfiguration.cs` (new), `Persistence/Configurations/ApplicationUserConfiguration.cs`, `Migrations/20261009173930_AddPositionsAndPermissions*`. WebApi: `Authorization/PermissionAuthorization.cs` (new), `Program.cs`, `Controllers/EmployeesController.cs`, `Services/RolePositions.cs` (new), `Persistence/DbSeeder.cs`. SQL: `sql/AddPositionsAndPermissions.sql`, `sql/SeedDefaultPositions.sql`.

**Build:** 0 errors, 0 code warnings. **Verified offline:** old-vs-new policy parity for the 7 roles × 29 policies (with position and via the safety net) — 0 mismatches. **Not verified:** migration + seed not applied (the seed SQL was never executed, so a syntax error would only show on the server); app not run; cache invalidation not exercised.


## 2026-10-10 — Phase 3: departments, positions, permission matrix, hierarchy, add employee by position (positions plan)

All SystemAdmin only (`ManageDepartments`, `ManageEmployees`, new `ManagePositions`). «الأقسام والمسميات» replaces the old Departments screen (manager picker and «دور القسم في النظام» removed — cancelled); new PositionsController (positions CRUD + «الهيكل التنظيمي») and PermissionsController («مصفوفة الصلاحيات»); Employees create/edit pick department → POSITION (`PositionAssignmentService`; the role cards are gone). Department manager = `ManagedDepartmentId`, kept in sync with the «مدير القسم» position. Replacing a held manager position: the admin picks the old holder's new position in the same form. «فروعه» positions: one branch (`ManagedBranchId`) until phase 4. Full description: `permissions.md` → "Phase 3". Build 0/0, **not run**.

## 2026-10-10 — Positions plan phases 4–6: scope, hierarchy, «فروعه» routing (pointer)

Built, NOT run; SQL `sql/AddUserBranchesAndEscalations.sql` not applied (after `SeedDefaultPositions.sql`).
- **Branch tickets' handler = EVERY ResolveTickets holder whose «فروعه» (UserBranch ∪ ManagedBranchId) contains the branch** (was the one branch manager). Stage-7 «تأكيد الاستلام» likewise uses ConfirmMaintenanceWork. First one to resolve/confirm wins (conditional UPDATE claim); the second is refused with the first one's name.
- Ticket / visit / audit / visit-group lists and pages follow the permission's scope (`IOrgScopeService.ScopeAsync`).
- Escalation of missed visits and overdue tickets/tasks (1/3/7 days, `EscalationService`), and approval routing (quotations, invoices, stage-8 close notices → the nearest covering approver above the requester), both through `IHierarchyResolver`.
- The employee form's «فروعه» picker is a multi-select; the branch manager is assigned only on the Branches screen.
Full details, the routing-point table (R1–R9), the smoke test and behaviour changes: `permissions.md` → "Phases 4–6".
