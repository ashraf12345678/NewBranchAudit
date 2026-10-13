# BranchAudit — Tickets: assignment, resolve/validate workflow, due dates, invoices, attachments

> Moved verbatim from the root CLAUDE.md on 2026-09-26 (original: MemoryClaude/CLAUDE.backup.md). Sections keep their original order and dates; later dated sections in other MemoryClaude files may supersede them — see the index in CLAUDE.md.

## Tickets: "Assigned To" column/field (2026-09-15, later same day)

**Request:** show who a ticket is assigned to, in the ticket views.

**Design basis:** there's no `AssignedToUserId` (or similar) column on `Ticket` — per the ticket-workflow policy defined this same day (project doc `ticket-workflow-assignment-resolution-closure-rules.md`, not yet built), every ticket source's Handler is the branch's Branch Manager. So "assigned to" is derived, the same way `DashboardController`/`BranchesController` already derive `BranchManagerName`: the `BranchManager`-role user whose `ApplicationUser.ManagedBranchId` equals the ticket's `BranchId`. No schema change.

**What was built**, all under `src/BranchAudit.WebApi/`:

- **`TicketsController`** — new private `GetManagerByBranchIdAsync()` (same lookup pattern as `DashboardController.BuildBranchRowsAsync`, factored out here too since three actions now need it) returns `Dictionary<int, ApplicationUser>` keyed by `ManagedBranchId`. `Index()`, `Branch()`, and `Details()`/`BuildTicketDetailsViewModelAsync` all use it to populate the new fields below.
- **`Models/TicketsViewModels.cs`** — `TicketRow` gained `BranchId` (server-side only, not rendered — needed to look up the manager per row) and `AssignedToName`. `TicketDetailsViewModel` gained `AssignedToName` and `AssignedToEmail`.
- **Views** — `Tickets/Index.cshtml` and `Tickets/Branch.cshtml` both got a new "المسؤول" column between الوصف and تاريخ الفتح (colspan on the "no tickets" empty-state row bumped by 1 accordingly in `Index.cshtml`: now `9/8/8/7` depending on `showBranchColumn`/`canClose`, was `8/7/7/6`). `Tickets/Details.cshtml` got a new "المسؤول عن الحل" field next to "تاريخ الفتح", showing the manager's name and email (email `dir="ltr"` so RTL doesn't mirror it), or "غير محدد" when the branch has no manager assigned yet.

**Caveats:** built over the remote-device file bridge (no `dotnet build`/shell access), same standing limitation as every other change in this file. **Not build-verified.** Before relying on this: run `dotnet build`, then confirm a ticket on a branch with an assigned manager shows that manager's name (and email, on Details) in all three views, and a ticket on a branch with no manager shows "غير محدد" instead of an exception.

## Ticket resolve/validate workflow (2026-09-15, later same day)

**Note:** a first attempt to append this section reported success but did not actually persist — same failure mode already documented above ("very first attempt to commit this section... did not actually persist"). Re-appended here along with the section below it; if a future session finds either missing again, don't assume they were never written — re-read the file fresh before redoing the work.

**Request:** a BranchManager closing a ticket should not actually close it — it should mark it "Resolved." Only QualityManager may close (approve) or reopen (reject) a ticket. Handle it in the view — i.e. per-role buttons/actions, not a new role-controller split.

This implements the policy already written down the same day in the (until-then undone) design doc for the ticket lifecycle — Open → Resolved (Handler) → Closed (Validator) or → Reopened (Validator, with feedback) → back to Resolved, etc. — scoped to just what was asked: no notification system, no change to the separate `Rejected` status, no new "who can open a ticket" entry point.

**What was built**, all under `src/BranchAudit.WebApi/` plus one `Domain` enum, over the remote-device file bridge (`device_stage_files`/`device_commit_files` — `device_bash` wasn't available this session either, same standing limitation as most of this file):

- **`TicketStatus` enum** (`Domain/Enums/TicketStatus.cs`) gained `Resolved = 5` and `Reopened = 6`. No migration needed — `Status` is stored as a string column (`HasConversion<string>().HasMaxLength(20)`, see `TicketConfiguration`), and both new names fit under 20 chars.
- **`Policies.CloseTickets` was replaced** with two policies: `ResolveTickets` (BranchManager — mark a ticket Resolved) and `ValidateTickets` (QualityManager — approve/reject a Resolved ticket). `Program.cs`'s `AddAuthorization` block updated to match.
- **`TicketsController`**: `Close(ticketId, resolutionNotes, evidenceImages)` was renamed `Resolve` and now sets `Status = Resolved` instead of `Closed` (still requires the resolution description + at least one evidence photo server-side, same as before; now also rejects if the ticket is already `Resolved`/`Closed`). Two new actions, both `[Authorize(Policy = Policies.ValidateTickets)]`: `Approve(ticketId)` (only valid from `Resolved` — sets `Status = Closed`, `ClosedAt`, `ClosedById`) and `Reopen(ticketId, rejectionReason)` (only valid from `Resolved`, `rejectionReason` mandatory server-side — sets `Status = Reopened`). Every transition still writes a `TicketStatusLog` row, same pattern as before.
- **Views** — `Tickets/Index.cshtml` and `Tickets/Details.cshtml` now branch on role *and* ticket status: BranchManager sees "حل التذكرة" (opens the existing popup, content relabeled from "إغلاق" to "حل") only when the ticket is `Open`/`Reopened`; QualityManager sees "اعتماد الإغلاق" (a plain confirm-and-post form, no popup — `Approve`) and "رفض" (opens a new popup requiring a rejection reason — `Reopen`) only when the ticket is `Resolved`. `Tickets/Branch.cshtml` is unchanged behaviorally (still read-only, still excludes only `Closed`/`Rejected`) but got the same status-label fix below.
- **`_CloseTicketModal.cshtml` was reused, not renamed** (no `device_bash` this session either, so an actual rename — delete-and-recreate — wasn't attempted; renaming it is a nice-to-have for a future session with shell access). It now posts to `Tickets/Resolve` and reads "حل التذكرة" throughout. **New `_RejectTicketModal.cshtml`** posts to `Tickets/Reopen`.
- **Status labels/badges**: `StatusLabel`/`StatusBadgeClass` in all three ticket views gained explicit `"Resolved"`/`"Reopened"` cases (previously anything that wasn't `Open`/`InProgress`/`Closed` fell into the `Rejected` badge/label by default — a `Resolved` or `Reopened` ticket would have shown as "مرفوضة" (Rejected) otherwise). New CSS classes `.status-resolved` (teal) and `.status-reopened` (orange) in `wwwroot/css/site.css`.
- **`DashboardController`**'s open-ticket counts (`Status != Closed && Status != Rejected`) needed no change — `Resolved`/`Reopened` tickets are still neither `Closed` nor `Rejected`, so they correctly keep counting as open/outstanding work until a QualityManager actually approves them.

**Deliberately not done** (see the open questions in the original design doc, still unresolved): no notification to the Handler on Reopen beyond the status log + the ticket showing "Reopened" in their list; the `Rejected` status's relationship to this 4→6-state model is still undecided and was left untouched; no new "who can create a Manually-Reported ticket" entry point (see the next section — it was partly answered later the same day, for BranchManager specifically).

**Caveats: not build-verified** (no `dotnet build`/shell access from this session — same standing limitation as everything else in this file). Before relying on this:
1. `dotnet build`.
2. As a seeded BranchManager, resolve an `Open` ticket through the popup (description + at least one photo) — confirm it shows "تم الحل" (teal badge), not "مغلقة", and that the "حل التذكرة" button disappears afterward.
3. As a seeded QualityManager, open that same ticket: confirm "اعتماد الإغلاق" and "رفض" both appear only now (not while it was `Open`), that Approve closes it (badge → "مغلقة", `ClosedAt`/`ClosedById` populated, appears in the status log), and that a fresh resolve/Reject cycle on a different ticket shows "أعيد فتحها" (orange badge) with the rejection reason visible in the status log, and that the BranchManager can resolve it again from there.
4. Confirm a BranchManager POSTing directly to `Tickets/Approve` or `Tickets/Reopen` gets a 403 (policy-denied), and a QualityManager POSTing to `Tickets/Resolve` likewise — `[Authorize(Policy = ...)]` on each action should still be the real enforcement, not just the view hiding the buttons.

## Dark/light theme, responsive mobile sidebar, mandatory branch manager, and the ticket "data wave" (2026-09-19)

Session summary: theming and layout work, plus a policy tightening (every branch must have a manager), plus four related additions to the `Ticket` model — due dates, invoices, scheduled visits, and a split on what a ticket photo documents.

- **Migrations folder created**: `InitialCreate` (consolidating the entire model as it stood, including the previously-undocumented Department work above) plus three incremental migrations — `AddTicketDueDate`, `AddInvoicesAndRequiredInvoice`, `AddScheduledVisits` — all under `src/BranchAudit.Infrastructure/Migrations/`, all timestamped 2026-09-18. This resolves the "no Migrations folder" / dev-DB-schema-drift issues flagged repeatedly earlier in this file (see "Stale or contradicted content" above) — but re-verify by actually applying them to a dev DB and exercising `Visits/Create`, since nothing in this session's evidence trail confirms that was done.
- **Light/dark theme**: `wwwroot/css/site.css` now defines all color tokens as `--rgb-*` custom properties on `:root` (dark, the default) with a full override block under `:root[data-theme="light"]` (page/surface/border/text/accent/danger/warning/scrollbar tokens all redefined). `_Layout.cshtml`'s `<head>` runs a small inline script *before* first paint that reads `localStorage.getItem('theme')` and stamps `data-theme="light"` on `<html>` if needed, avoiding a flash of the wrong theme. A new `#theme-toggle` header button (moon/sun Lucide icons, one hidden via CSS depending on `data-theme`) is wired up in `wwwroot/js/site.js`: flips the attribute and persists the choice to `localStorage`. Because every view's Tailwind classes already referenced `rgb(var(--rgb-*))` tokens (established in the original 2026-09-14 theme pass), this was a CSS-variable-scheme change, not a per-view rewrite — no `.cshtml` markup needed to change for this.
- **Responsive / mobile sidebar**: the header gained a `#sidebar-toggle` hamburger button (`md:hidden`, only visible below Tailwind's `md` breakpoint) and the layout gained a `#sidebar-backdrop` overlay element. `site.js` toggles a `.sidebar-open` class on both `#sidebar` and the backdrop to slide the sidebar on/off canvas on small screens, closing it on Escape, on backdrop click, and automatically after following any sidebar nav link. This closes the exact gap the old "UI theme (2026-09-14)" section flagged ("a mobile toggle hook that has no corresponding button in the markup yet").
- **Mandatory branch manager**: `BranchesController.Create` now **requires** `managerUserId` — creating a branch without picking an existing, unassigned `BranchManager`-role user is rejected server-side (`"مدير الفرع مطلوب..."`). `Update` can no longer unassign a branch's manager either — the "-- بدون مدير --" option was removed from `Views/Branches/Edit.cshtml` entirely; a branch's manager can only be *reassigned* to another eligible `BranchManager`, never cleared. Branches that already had no manager before this rule (only reachable via direct DB edits) still load without erroring — `LoadBranchesViewModelAsync` doesn't block them — but `Edit` on one of them will now force picking a manager to save any other change.
- **Ticket attachment split**: new `AttachmentPurpose` enum (`Resolution`=0 default / `Creation`=1) on `TicketAttachment.Purpose`, distinguishing evidence photos uploaded when a ticket is first reported (`TicketsController.Create`'s `evidenceImages`, optional) from photos proving the fix (`TicketsController.Resolve`'s `evidenceImages`, still mandatory — at least one). Existing rows predate the field and backfill to `Resolution`. The enum's own doc comment warns `Resolution` must stay the zero value, because of how EF Core treats a property's CLR default as a "not explicitly set" sentinel — don't reorder these members.
- **`Ticket.DueDate`** (nullable `DateTime`, settable only on manual creation via `TicketsController.Create`'s new `dueDate` parameter) + computed `Ticket.IsOverdue` (past due and not `Closed`). Nothing auto-generates a due date for auto-generated (audit-triggered) tickets.
- **`Invoice` entity + `Ticket.RequiredInvoice`**: `TicketsController.Resolve` gained a "did resolving this need an invoice?" checkbox (`requiredInvoice`) plus up to 3 amount+image invoice slots (`invoiceAmounts`/`invoiceImages`, parallel lists matched by index). Each slot must be fully filled (amount **and** image) or left fully empty — a half-filled slot is rejected server-side; if `requiredInvoice` is checked, at least one fully-filled slot is mandatory. New read-only `InvoicesController.Index` (gated by the existing `Policies.ViewDashboard`, not a new policy) lists every invoice with its ticket/branch/uploader and a running total; new sidebar link "الفواتير".
- **`ScheduledVisit` entity + `ScheduledVisitsController`**: an admin (new `Policies.ManageScheduledVisits`, fullAdminRoles) schedules a Supervisor to visit a specific branch on a specific date via `Index`/`Create` — validated server-side against that Supervisor's actual `SupervisorBranch` assignments (can't schedule a visit to a branch they're not linked to). The Supervisor sees their own schedule read-only via a new `Calendar` action (`Policies.SubmitVisits`), and via a new sidebar link "تقويم الزيارات". Deliberately **not** linked to `Audit` at all, per `ScheduledVisit.cs`'s own doc comment — nothing auto-creates, auto-links, or auto-updates `Status` based on whether an audit actually happened; `Scheduled`/`Done`/`Missed` transitions are unimplemented beyond the `Scheduled` default. New sidebar link "جدولة الزيارات" for the admin list.

**Deliberately not done**: no automatic Scheduled→Done/Missed transition tied to actual `Audit` submissions (flagged as a future decision in `ScheduledVisit.cs` itself); no notification/reminder for an upcoming or overdue scheduled visit or overdue ticket — `IsOverdue`/the calendar are both purely informational today.

**Not build-verified** — same standing caveat as the rest of this file; the existence of working EF migrations (see the Migrations note above) is reasonable circumstantial evidence the project builds, but nothing in this update ran `dotnet build` directly. Before relying on this:
1. `dotnet build`, then apply the 4 migrations to a dev database.
2. Toggle the theme button and confirm every page (not just Dashboard) reads legibly in both themes — the light-mode override block is new and hasn't been eyeballed page-by-page.
3. Resize the browser below the `md` breakpoint and confirm the hamburger opens/closes the sidebar correctly, including on a page reached via a direct URL (not just via nav).
4. As QualityManager, try creating a branch with no manager selected (should be rejected) and try clearing a manager on `Branches/Edit` (option should no longer exist).
5. As BranchManager, resolve a ticket with "هل تطلبت التذكرة فاتورة؟" checked but no invoice slot filled (should be rejected), then again with one slot filled (should succeed and show up on `Invoices/Index`).
6. As QualityManager, schedule a visit for a Supervisor to a branch they're *not* assigned to (should be rejected) and then to one they are (should succeed and appear on that Supervisor's `ScheduledVisits/Calendar`).

## 2026-10-01 — Corrected-on-site answers don't generate tickets

`SubmitAuditCommandHandler` now opens an auto ticket only when `question.IsTicketTrigger && !answer.CorrectedOnSite`. A supervisor ticks "تم التصحيح فورًا" on a negative answer (stored as `AuditAnswer.CorrectedOnSite` / `CorrectionNote`). Everything else about that answer (deduction, OccurrenceCount, severity used for later escalation, photos) is unchanged, so a later repeat of the same issue still escalates as before. Details: `visits-audits.md` → "2026-10-01 — تم التصحيح في الموقع". The audit report's failed-items table shows per item whether it was corrected, ticketed (with status), or left as an alert (`audit-report-pdf.md`, same date).

**Verified** on a restored DB copy (two corrected trigger questions → no tickets; an uncorrected one → ticket #36). **Not verified:** dashboards/KPIs that might assume "every negative trigger answer has a ticket" — none was found by grep, but no dashboard was opened.

## 2026-10-02 — Ticket types get their own page (TicketTypesController)

**Request:** move ticket-type management out of Questions/Index (which could only create) into its own admin page with list/add/rename/deactivate. Inactive types must not be offered for a NEW ticket or as a question's default, while existing tickets/questions keep showing the name.

**What was built:**
- `TicketTypesController` (`Policies.ManageTemplates`, same as Questions/Templates): `Index`, `Create`, `Update` (inline Name/NameEn, like the category rename), `ToggleActive` (soft — `IsActive`, never deleted). POSTs use `[ValidateAntiForgeryToken]`; empty or duplicate names (against any type, active or not) → `ErrorMessages`. `Views/TicketTypes/Index.cshtml` + `Models/TicketTypesViewModels.cs` show the name, English name, tickets using it, active questions using it as `DefaultTicketTypeId`, and a نشط/غير نشط badge.
- Removed: the «أنواع التذاكر» card on Questions/Index (now a «إدارة أنواع التذاكر» link) and `QuestionsController.CreateTicketType`.
- Navigation: an Admin hub card «أنواع التذاكر» (count of active types, `AdminViewModel.TotalTicketTypes`) next to «الأسئلة والقوالب», whose blurb no longer mentions ticket types. `"TicketTypes"` was added to `_Layout`'s `IsSettingsArea()` so «الإعدادات» stays lit. There is no separate sidebar link: the admin link group was removed on request on 2026-09-30, and every admin screen is reached from the hub.
- Pickers:
  - `Tickets/Create` and `TicketsController.Create` already used/accepted only active types (unchanged).
  - Question create: the dropdown is active-only and the server rejects an inactive type.
  - Question edit: the dropdown is active types + the question's current type (labelled «(غير نشط)»), and the server accepts an inactive type only if it is unchanged.
  - Auto-generated tickets from a question whose type was later deactivated still use that type (`SubmitAuditCommandHandler` unchanged).
- Copy/move of questions (`questions-templates.md`, same date) carries `DefaultTicketTypeId` over as-is (types are global).

**Files:** `Controllers/TicketTypesController.cs` (new), `Models/TicketTypesViewModels.cs` (new), `Views/TicketTypes/Index.cshtml` (new), `Controllers/QuestionsController.cs`, `Views/Questions/{Index,EditQuestion}.cshtml`, `Controllers/DashboardController.cs` + `Models/DashboardViewModels.cs` (hub count), `Views/Dashboard/Admin.cshtml`, `Views/Shared/_Layout.cshtml`, `Resources/SharedResource.en.resx`.

**Build:** 0/0, no schema change. **Verified** (curl, throwaway DB copy):
- The page returns 200 with counts equal to SQL.
- Create works; duplicate and empty names are rejected with the right errors.
- Rename works (clearing NameEn → NULL); deactivate works.
- The inactive type is gone from the create-question dropdown and is rejected by a CreateQuestion POST. EditQuestion still shows it «(غير نشط)», and saving keeps it.
- Tickets/Index and Details still show its name.
- The old `Questions/CreateTicketType` → 404.
- The hub card is present, and «الإعدادات» is active on the page.

**Not verified:** Tickets/Create as a BranchManager (no account — the filter there is pre-existing code); browser rendering / English / dark.

## 2026-10-07 — QualityManager and OperationsManager can open tickets manually

**Request:** let QM and Ops create tickets (today BranchManager only), for any active branch, with the same form and the same maintenance work-order path; show the creator; tell the branch manager; entry points; closing rules unchanged.

**What changed:**
- **Policy:** `CreateTickets` = BranchManager + `fullAdminRoles` (QM, Ops). MaintenanceManager, CEO, Supervisor, SystemAdmin still can't create (and the MaintenanceManager still has no ticket policies at all).
- **`TicketsController.Create`:** `PicksBranch` = caller is not a BranchManager. GET no longer requires an own branch for QM/Ops. POST gained an optional trailing `int? branchId` (new field; no existing field or route renamed): QM/Ops must post an **active** branch (re-checked in the DB, error «لازم تختار فرع نشط للتذكرة.»); a BranchManager's ticket always goes on its `ManagedBranchId` (a posted `branchId` is ignored). Everything else is the same code: type/severity/description/due date/optional images, optional «تحويل لقسم», `CreatedManually = true`, `CreatedById` = creator, the Open `TicketStatusLog` row with `ChangedById` = creator, and `IWorkOrderService.AttachIfMaintenanceAsync(ticket, department, createdById, User)` — so routing to the «قسم صيانة» department creates the stage-1 work order exactly as for a branch manager, with the creator as actor.
- **Creator shown:** `Tickets/Details` «أنشأها: {name} · {role}» (`TicketDetailsViewModel.CreatedByRole`, `MaintenanceText.RoleLabel` of the creator's role) + the existing «(يدويًا)/(تلقائي…)». `WorkOrders/Details` «البلاغ»: the name was already the ticket creator; the **role now comes from the creator's account** (it came from the work order's first stage log, which for a backfilled work order is the QM/Ops who ran the backfill). No list shows a reporter column today, so none was added.
- **Branch manager:** sees the ticket on its list as usual (branch scope). Notifications: unrouted ticket → the branch manager is the Handler and gets the existing «تذكرة جديدة» notification (`NotifyTicketAssignedAsync`, creator excluded); routed to a department → the department manager gets that one, and the branch's active manager(s) now also get «{name} فتح تذكرة جديدة #N على فرعك (محوّلة لقسم X): …» through the existing `INotificationService.NotifyManyAsync` (Ticket link). No new mechanism.
- **Form (`Views/Tickets/Create.cshtml`):** required «الفرع» select for QM/Ops (keeps the choice on a validation error); intro, «بدون قسم» option and department hint reworded for them; breadcrumb/cancel go to `Tickets/Index` for them (BranchHome for the branch manager, as before).
- **Entry points:** «تذكرة جديدة» on `Tickets/Index` (QM/Ops only — the branch manager keeps its home-page action, unchanged) and on the QM dashboard header next to «جدولة زيارة». The Operations Manager's dashboard (`Dashboard/Index.cshtml`) has no quick-actions area, so it only gets the list button. Not added to the sidebar: no role has a create link there.
- **Closing rules:** unchanged and creator-agnostic — no rule looks at `CreatedById`. A QM/Ops-created ticket follows the normal flow: unrouted → the branch manager resolves, QM/Ops approve/reopen; routed → that department's manager resolves; maintenance → stage 8 close. So a QM/Ops who created it can still close it. Only pre-existing overlap: a QM/Ops who manages a department and routes a ticket to it is both Handler and Validator — that was already possible for department tickets, not new.

**Files:** `Program.cs`, `Authorization/Policies.cs`, `Controllers/TicketsController.cs`, `Controllers/WorkOrdersController.cs`, `Models/TicketsViewModels.cs`, `Views/Tickets/Create.cshtml`, `Views/Tickets/Details.cshtml`, `Views/Tickets/Index.cshtml`, `Views/Dashboard/_QualityManagerDashboard.cshtml`, `Resources/SharedResource.en.resx` (4 keys). No entity/migration change.

**Build:** 0 warnings / 0 errors. **Not verified:** not run (no database, no signed-in session). Checklist: QM and Ops can create for any active branch and get «لازم تختار فرع نشط» without one (also with a forged inactive id); BranchManager form unchanged (no picker, own branch, back to its home); routing to the maintenance department creates a work order whose «البلاغ» shows the QM/Ops name and role; the branch manager sees the ticket and gets a notification in both cases (routed / unrouted); Supervisor, CEO, MaintenanceManager get AccessDenied on `Tickets/Create` (GET and POST).

## 2026-10-08 — Maintenance-type tickets are routed to the maintenance department

**Request:** auto-route maintenance-type tickets to the department flagged `IsMaintenance` (never by name): pre-select it on Tickets/Create (user may change it), route audit-generated ones at creation through the same work-order hook, warn when they end up unrouted, no change to existing tickets or to non-maintenance behaviour.

**How an auto ticket's type was (and still is) set:** `SubmitAuditCommandHandler` — a ticket-trigger question (`IsTicketTrigger`) with a negative answer not «تم التصحيح في الموقع» opens a ticket whose `TicketTypeId = AuditQuestion.DefaultTicketTypeId` (required; submit fails without it). The category is not involved. Audits are the only automatic ticket source. Before this change nothing marked a type as "maintenance" (TicketType had only Name/NameEn/IsActive) — so, by the user's choice (option 1 of 3), a flag was added.

**What was built:**
- **`TicketType.IsMaintenance`** («نوع صيانة», one type at most — filtered unique `IX_TicketTypes_OneMaintenance`). Set on `TicketTypes/Index` (new column + `ToggleMaintenance` POST, `ManageTemplates`); turning it on while another type holds it is refused with that type's name (same pattern as the department flags). An inactive flagged type still counts for audits (old questions keep opening tickets of it) but is not offered on the form.
- **Tickets/Create (all creator roles):** `TicketCreateViewModel.MaintenanceTicketTypeId` / `MaintenanceDepartmentId` (active only). Script in the view: choosing the maintenance type fills «تحويل لقسم» with the maintenance department **unless the user already touched the department dropdown**; switching to another type clears the department **only if the script filled it and the user didn't change it**. No maintenance department → no auto-fill + hint under the dropdown («لا يوجد قسم صيانة محدد في النظام…»). Validation-error re-render now keeps the posted type and department (`Posted`, `SelectedTicketTypeId`, `SelectedDepartmentId`, via a `RedisplayAsync` local function in the POST) and the script never auto-fills a posted form. **Server saves exactly what was posted** — no override (a maintenance-type ticket with «بدون» or another department is saved that way).
- **Audit-generated tickets:** the handler loads the flagged type id + the active `IsMaintenance` department once; a generated ticket of that type gets `AssignedToDepartment` = that department and `ITicketWorkOrderHook.AttachIfMaintenanceAsync` (new Application interface, WebApi `Services/TicketWorkOrderHook` → the existing `IWorkOrderService.AttachIfMaintenanceAsync`, actor = the supervisor). Same single `SaveChangesAsync` → audits stay all-or-nothing. `NotifyTicketAssignedAsync` then notifies the department's manager (MaintenanceManager → work-order link, existing behaviour). Stage log role = Supervisor.
- **No maintenance department:** the ticket is created unrouted as before. **Warnings** (`IDepartmentSetupService.Maintenance`, shown on Departments/Index, the maintenance home for QM/Ops/MaintenanceManager, and the Ops home): «لا يوجد نوع تذكرة محدد كـ«نوع صيانة»…» when no type is flagged; «فيه N تذكرة مفتوحة من نوع «X» من غير قسم…» for Open/InProgress/Reopened tickets of the flagged type with no department (includes pre-existing ones). These are NOT picked up by «إنشاء أوامر العمل الناقصة» until routed to the maintenance department (`BackfillCandidates` unchanged).
- Existing tickets: untouched. Non-maintenance types: unchanged (no routing, no hook call). No route or policy changes.

**Read-only check for existing unrouted maintenance-type tickets** (after the migration + flag are set):
```sql
SELECT COUNT(*) FROM Tickets t JOIN TicketTypes tt ON tt.Id = t.TicketTypeId
WHERE tt.IsMaintenance = 1 AND t.AssignedToDepartmentId IS NULL
  AND t.Status IN ('Open', 'InProgress', 'Reopened');
```

**Files:** `Domain/Entities/TicketType.cs`, `Infrastructure/Persistence/Configurations/TicketConfiguration.cs`, migration `20261008154839_AddTicketTypeMaintenanceFlag` (+ snapshot), `sql/AddTicketTypeMaintenanceFlag.sql`, `Application/Common/Interfaces/ITicketWorkOrderHook.cs` (new), `Application/Audits/Commands/SubmitAudit/SubmitAuditCommandHandler.cs`, `WebApi/Services/TicketWorkOrderHook.cs` (new), `Program.cs`, `Controllers/TicketTypesController.cs`, `Models/TicketTypesViewModels.cs`, `Views/TicketTypes/Index.cshtml`, `Controllers/TicketsController.cs`, `Models/TicketsViewModels.cs`, `Views/Tickets/Create.cshtml`, `Services/DepartmentSetupService.cs`, `Resources/SharedResource.en.resx` (10 keys).

**Build:** 0 code warnings / 0 errors (the only warnings are the pre-existing SixLabors.ImageSharp NuGet advisories NU1902/NU1903). Migration read and clean (AddColumn default false + filtered unique index).

**Not verified:** app not run, nothing run against any database, migration not applied. Checklist: apply `sql/AddTicketTypeMaintenanceFlag.sql` (after `AddDepartmentSystemFlags.sql`); flag «صيانة» on TicketTypes; on Tickets/Create choose it → department auto-filled; change department → kept when switching type; switch type back without touching → cleared; validation error → posted type/department kept; no maintenance department → hint, no auto-fill; submit an audit with a negative answer on a question whose default type is the flagged one → ticket routed to the maintenance department + stage-1 work order in WorkOrders + MaintenanceManager notified; a non-maintenance auto ticket stays unrouted (branch manager) exactly as before; unrouted maintenance-type ticket count shows in the warnings for QM/Ops.


## 2026-10-09 — Positions plan phase 2: role checks replaced by permissions

Every "is this user role X" decision in this area now asks for a permission (positions plan, `permissions.md` → "Phase 2" has the full table). In short: a "branch manager" = holder of `ViewBranchHome` (own-branch tickets, resolve, no branch picker, branch-manager lists, stage-7 notifications); ticket items in «مهامي» = holders of `ResolveTickets`; "the MaintenanceManager" for ticket→work-order redirects = holds `ViewMaintenance` but not `ViewTickets`; maintenance approvers = holders of `ApproveMaintenanceSpend`; stage-8 / branch-without-manager notifications = holders of `ValidateTickets`; group-visit results = holders of `DecideVisitGroups`; manual grading = holders of `ManageAssessments` (adds Ops — flagged). Handler rule unchanged: department tickets → `ManagedDepartmentId`. Stored `ActorRole` text in logs is unchanged (legacy). Build 0/0, **not run**.

## 2026-10-10 — Positions plan phases 4–6: scope, hierarchy, «فروعه» routing (pointer)

Built, NOT run; SQL `sql/AddUserBranchesAndEscalations.sql` not applied (after `SeedDefaultPositions.sql`).
- **Branch tickets' handler = EVERY ResolveTickets holder whose «فروعه» (UserBranch ∪ ManagedBranchId) contains the branch** (was the one branch manager). Stage-7 «تأكيد الاستلام» likewise uses ConfirmMaintenanceWork. First one to resolve/confirm wins (conditional UPDATE claim); the second is refused with the first one's name.
- Ticket / visit / audit / visit-group lists and pages follow the permission's scope (`IOrgScopeService.ScopeAsync`).
- Escalation of missed visits and overdue tickets/tasks (1/3/7 days, `EscalationService`), and approval routing (quotations, invoices, stage-8 close notices → the nearest covering approver above the requester), both through `IHierarchyResolver`.
- The employee form's «فروعه» picker is a multi-select; the branch manager is assigned only on the Branches screen.
Full details, the routing-point table (R1–R9), the smoke test and behaviour changes: `permissions.md` → "Phases 4–6".

## 2026-10-13 — Tickets page («التذاكر») redesign: filters without a page reload

**Request:** `docs/design/tickets/PROMPT.md` (images + `tickets-mockup.html`; every number in them is sample data). Header + KPI cards + charts, a sticky filter bar, an SLA table and a side panel; **no filter may reload the page**. The plan was approved before coding, including the definitions of the numbers that had no source (below).

**What was built**
- **One filter model, one query.** `Models/TicketsFilter.cs` is bound from the query string by `Index`, `Results` and `Stats`. Keys: `status`, `sev` (multi), `city`, `branch`, `type`, `handler` (`bm` = no department → branch manager, `d{id}` = department), `from`/`to` (business dates on CreatedAt), `overdue`, `mine`, `q`, `sort` (id|branch|severity|sla), `dir`, `page` (25 rows), `range` (week|month|quarter|year = `ExecutiveRanges`).
- `Normalize()` folds the old links in: `?severity=High` → `sev=High`; `?openOnly=true` → `status=active`. `status=active` = Status != Closed && != Rejected. `status=closing` = `ClosureQueue.AwaitingClosure` (the «بانتظار اعتماد الإغلاق» card).
- **`Services/TicketListQuery`** (scoped) is the only place the filtering lives:
  - `Scoped` = the old Index scope Where, moved unchanged (ScopeAsync + the managed department).
  - `ApplyPlace` = city + branch, which affect both the stats and the table.
  - `ApplyTable` = every other filter; `ApplyStatus`.
  - The tab counts come from one `GroupBy(Status)` that respects every other filter.
  - The projection reads only the needed columns; the work-order id and stage are correlated subqueries (no N+1).
- **Row actions:** `SetActions` = `TicketsController.CanResolveTicket` + the existing confirm (stage 7 + «فروعه») and validate (ValidateTickets + Resolved, stage 8 for a work-order ticket) conditions. «بانتظار قراري» runs `SetActions` over light rows (`AwaitingMeIdsAsync`) — never a SQL copy of the rules.
- `ManagerByBranchIdAsync` moved here from the controller (same lookup).
- **`Services/TicketStatsService`** = every number of the header, cards and charts (period + city + branch only):
  - open = `TicketListQuery.IsOpen`; overdue = `IsOverdueOn` (= `Ticket.IsOverdue` in SQL form); awaiting closure = `ClosureQueue`.
  - Resolution time = `NetworkQueries.AverageResolutionDaysForTicketsAsync` (new overload of the same formula over a scoped ticket query; the branch-id overload is unchanged).
- **Numbers that had no source before (definitions agreed in the plan):**
  - ring «% في موعدها» = of the tickets closed in the period that have a DueDate, the share closed on or before it (business date). No due date → not counted; none → «—».
  - Reopen rate = of the tickets first resolved in the period, the share with ≥ 1 Reopened log.
  - Overdue columns per week = DueDate in that week, already passed, and not closed by it.
  - Open / high-open sparklines + «± عن الأسبوع الماضي» = the state at each week end, rebuilt from TicketStatusLogs. **Left out** when any ticket in the set has no log, or when the rebuilt "now" ≠ the live count.
  - Reopen sparkline = Reopened logs per week.
  - No sparkline for overdue / awaiting closure (DueDate edits and stage-8 entry are not logged); they get «أقدمها …» lines instead.
  - The donut and «أكثر الفروع تذاكر» (top 6) count the tickets opened in the period. «عمر المفتوحة» = all open tickets by age from `AppClock.Today`.
- **Controller:** `Index(TicketsFilter)`, new `Results`, `Stats`, `Preview/{ticketId}`.
  - `Preview` = the same access check as Details: `CanViewTicketAsync` + `LoadTicketForDetailsAsync`, extracted and shared.
  - `Resolve`/`Approve`/`Reopen` take `returnUrl`: local only (`Url.IsLocalUrl` → `LocalRedirect`), otherwise the Referer as before. Rows, panel and the two modals post the current filtered URL (`.js-return-url`, refreshed on submit by the script).
- **Views:**
  - `Index.cshtml` (rewritten): a `<form method="get" id="tk-filter">` — the top-bar search + period join it via `form=`, so a no-JS submit gives the same result.
  - `_TicketsResults` (tab counts as JSON, chips, table → cards on a phone, pager), `_TicketsStats` (`_HomeHeader` Wide + 5 cards + charts), `_TicketPreview` (side panel; photos with `data-lightbox`).
  - `HomeHeaderModel.Wave` (new, default true) hides the 👋 for a title instead of a greeting.
- **`wwwroot/js/tickets-index.js`:**
  - One state (the form); `fetch` + swap; `history.replaceState`; search debounced 300 ms; `/` focuses the search.
  - An `AbortController` cancels the previous request. Loading = dimmed + shimmer; on error «إعادة المحاولة» and the old results stay.
  - 401 / redirect → the session banner (same pattern as Audits/Create). `Stats` is fetched only when period, city or branch change.
  - Chart.js 4.4.4 (same CDN): the trend chart (lines + overdue bars, newest week on the start side) and the donut (a slice click filters the table) are **updated in place** (canvases never replaced) and recoloured on `raqib:themechange`.
  - Count-up on first load only. The panel is moved under `<body>`: an ancestor of `<main>` creates a containing block for `position: fixed`.
- **`wwwroot/css/tickets-index.css`:** tokens and logical properties only.
  - Mobile: KPI cards 2 per row, charts stacked, filters in a collapsible «الفلاتر» sheet, table as cards, panel full width.
  - `prefers-reduced-motion` turns every animation and transition off.
  - The overdue dot pulses 4 times, not forever: an endless animation kept Chrome's screenshot capture from ever finishing during the test.
- Branch managers: no city / branch filters, no branch column, no «أكثر الفروع تذاكر» (the server scope applies anyway).
- **Follow-ups (not built):** export, kanban view, row checkboxes + bulk actions, comments in the panel («تعليق» in the mockup).

**Files:**
- New: `Models/TicketsFilter.cs`, `Services/TicketListQuery.cs`, `Services/TicketStatsService.cs`, `Views/Tickets/_TicketsResults.cshtml`, `_TicketsStats.cshtml`, `_TicketPreview.cshtml`, `wwwroot/js/tickets-index.js`, `wwwroot/css/tickets-index.css`.
- Changed: `Controllers/TicketsController.cs`, `Models/TicketsViewModels.cs` (removed `TicketsViewModel`; added `TicketSla`, `TicketsPageViewModel`, `TicketResultsModel`, `TicketStatsModel`, `TicketFilterOptions`, …), `Models/HomeHeaderModel.cs`, `Views/Shared/_HomeHeader.cshtml`, `Views/Tickets/Index.cshtml`, `_CloseTicketModal.cshtml`, `_RejectTicketModal.cshtml` (hidden `returnUrl`), `Services/NetworkQueries.cs`, `Program.cs` (2 DI lines), `Resources/SharedResource.en.resx` (+103).

**Build:** 0 errors; 10 warnings = the existing SixLabors.ImageSharp NuGet advisories.

**Verified** (app on http://127.0.0.1:5199 against a throwaway copy of the local DB, `BranchAuditDb_TicketsTest`, dropped afterwards; four users given a test password on the copy only; due dates / recent dates added to some tickets on the copy):
- QM, Ops, BranchManager and CEO: `Index`, `Results` (every filter, bad values), `Stats` (all ranges) → 200. The tab counts match SQL (15 = 11 open / 1 resolved / 3 closed; the branch manager 2).
- BranchManager: no city / branch filter, no branch column, no top branches; `Preview` of another branch's ticket → 404. CEO: no action buttons and no modals.
- In Chrome, **without a reload** (a window marker survived every step): severity toggle, «المتأخرة فقط», debounced search, chip ✕, «مسح الكل», KPI cards (open / awaiting closure), header sort (aria-sort), period switch (header and charts refreshed, table kept). The URL stayed in sync and a refresh with filters in the URL reopens the same view.
- Side panel: opens on a row click; Esc closes it; it shows the right buttons (QM on a Resolved ticket: «اعتماد الإغلاق» / «رفض»; none on an Open branch ticket); the source shows «زيارة …» for an audit ticket.
- Approve POST with `returnUrl=/Tickets?sev=High&status=Resolved&range=year` → 302 back to exactly that URL + success toast; an external `returnUrl` → ignored.
- Expired session (signed out in the background, then a filter change) → XHR 401 → the banner shows and the old results stay.
- Empty DB (all tickets deleted on the copy): every page 200, every section in place with 0 / «—» / short lines.
- Dark mode. A phone width (390px iframe): no horizontal scroll, 2 cards per row, collapsible filters, table as cards. English UI: every new label translated (only user data stays Arabic).
- Bugs found and fixed during the test: trend chart without a root type (index labels, overshooting curve); the panel's dim background not covering the top bar / sidebar; the cramped phone top bar; branch / city split apart in the phone cards; the endless pulse.

**Not verified:** the work-order chip «أمر عمل · مرحلة N/8» and «تأكيد الاستلام» (no work orders in the local data); «حل التذكرة» from the row / panel through the real modal (only the Approve POST was tested, with curl — `confirm()` dialogs block the browser tool); reduced motion in a real browser setting (CSS / JS code path only); a real touch device; a large data set (performance only reasoned: grouped counts, light «بانتظار قراري» rows, the status-log rebuild loads the window's logs).
