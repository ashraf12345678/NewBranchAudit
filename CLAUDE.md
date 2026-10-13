# CLAUDE.md — BranchAudit

Concise entry point. Detailed reference notes and the full chronological change log live in `MemoryClaude/` (see the index at the bottom). They are **not** auto-loaded — open the relevant file when a task touches that area. The pre-split original is kept unchanged at `MemoryClaude/CLAUDE.backup.md`.

## What this system does

BranchAudit tracks **supervisor visits to bank/retail branches**. A QualityManager-tier admin schedules a **Visit** (Supervisor + Branch + Template + date, optionally recurring); on that exact day the Supervisor opens it and submits an **Audit** (checklist of weighted Yes/No and Count questions) in one shot. Negative answers can auto-generate **Tickets** whose severity escalates with repeat occurrences at that branch. Branch Managers (or a routed Department's manager) resolve tickets; QualityManager-tier roles approve/reopen them, own templates, and see cross-branch dashboards. Audit reports render on screen and export to PDF.

UI: server-rendered **ASP.NET Core MVC** (Controllers + Views), **Arabic, RTL**, light/dark theme «Raqib Espresso» (Tailwind via CDN + `wwwroot/css/site.css` `--rgb-*` tokens; light default, `html.dark` — see "UI theme v2" below). Business-rule comments are in Arabic; identifiers and structural comments in English.

## Solution structure

```
BranchAudit.sln                 (.NET 8, Nullable + ImplicitUsings everywhere)
src/
  BranchAudit.Domain/           Entities, enums, Common/AppClock — no external deps
  BranchAudit.Application/      MediatR use cases (Audits/Commands/SubmitAudit), FluentValidation, interfaces
  BranchAudit.Infrastructure/   EF Core 8 + SQL Server, ASP.NET Identity (ApplicationUser), file storage, Migrations/
  BranchAudit.WebApi/           MVC controllers/views/models, Authorization/Policies.cs, Services/, Persistence/DbSeeder.cs, composition root
sql/                            Hand-exported SQL for each migration / data fix
MemoryClaude/                   Detailed docs + change log (this file's index below)
```

Dependency direction: `Domain ← Application ← Infrastructure ← WebApi`. Application never references Infrastructure.

Roles (`UserRole`): Supervisor, BranchManager, QualityManager, OperationsManager, MaintenanceManager, CEO (read-only), SystemAdmin (admin-area resources only). Current roles/entities/controllers/policies tables: `MemoryClaude/current-state.md`.

## Build, run, test

```bash
dotnet build BranchAudit.sln
dotnet run --project src/BranchAudit.WebApi          # https://localhost:58844 (launchSettings)

# EF Core migrations (design-time factory: Infrastructure/Persistence/ApplicationDbContextFactory.cs — no live DB needed)
dotnet ef migrations add <Name> --project src/BranchAudit.Infrastructure --startup-project src/BranchAudit.WebApi
dotnet ef migrations remove     --project src/BranchAudit.Infrastructure --startup-project src/BranchAudit.WebApi
dotnet ef migrations has-pending-model-changes --project src/BranchAudit.Infrastructure --startup-project src/BranchAudit.WebApi
```

- **2026-10-09: nothing migrates at startup** (the `Program.cs` block is empty) — apply `sql/*.sql` by hand with `sqlcmd -I` (filtered indexes need QUOTED_IDENTIFIER). `DbSeeder` (roles, QualityManager from `Seed:*`, department sync) is not called there either.
- **No test projects exist.** Verification = `dotnet build` (expect 0 warnings / 0 errors) plus manual/headless-browser smoke tests against a running app. Say explicitly what was and wasn't verified.

## Critical rules (apply to every task)

1. **Keep the docs current (standing rule).** After any change to roles, policies, entities/migrations, or controllers/actions: update the tables in `MemoryClaude/current-state.md`, and append a dated `##` section (request / what was built / files changed / build status / not yet verified) to the end of the relevant `MemoryClaude/*.md` topic file. Never delete older dated sections; if one becomes wrong, add an entry to the "Stale or contradicted content" list in `current-state.md`. Keep this root file under ~20k characters — detail goes in `MemoryClaude/`.
2. **Authorization = named policies** in `WebApi/Authorization/Policies.cs`, registered in `Program.cs` **from `Domain/Permissions/PermissionCatalog` = "the user's position holds the key"** (2026-10-09; who holds what = `PositionPermission` rows, not Program.cs; a new policy = a new catalog key). **Branches, employees, supervisors, departments, ticket types are SystemAdmin only** (fixed `RequireRole`). Run order after `AddVisitGroups.sql`: `AddPositionsAndPermissions.sql` → `SeedDefaultPositions.sql` → `AddUserBranchesAndEscalations.sql` (not applied). Scope/hierarchy/branch actors = one resolver, `Services/OrgScopeService` (`IHierarchyResolver`) — never a second copy. See `permissions.md`. Always enforce server-side, never just hide buttons. SystemAdmin must never get `ViewDashboard` (it gates `InvoicesController`), tickets, visits, or audit reports. Branch data scoping goes through `IBranchAccessService` / `IOrgScopeService.ScopeAsync`; per-ticket "who is the handler" through `TicketsController.CanResolveTicket` (= every ResolveTickets holder whose «فروعه» covers the branch, 2026-10-10).
3. **"Today"/"now" = `AppClock.Today`/`AppClock.Now`** (business timezone Africa/Cairo), never `DateTime.UtcNow` for calendar-date comparisons.
4. **RTL layout:** prefer logical Tailwind utilities (`ps-/pe-`, `ms-/me-`, `start-/end-`, `text-start/end`). Never put `dir="ltr"` on a `<td>`/block — wrap only the Latin text in `<span dir="ltr" class="inline-block">`.
5. **Enums stored as strings:** keep the zero value first/default (`AttachmentPurpose.Resolution`, `QuestionType.YesNo`) and set `.HasDefaultValue(...)` in the configuration — otherwise EF generates `defaultValue: ""`. Always read a generated migration before accepting it; regenerate unapplied migrations (`migrations remove` + `add`) rather than patching them, and export SQL to `sql/`.
6. **Soft delete only** (`IsActive = false`) for questions, templates, branches, users — old audits/reports must still resolve their rows. `AuditAnswer.GeneratedTicketId` is `.Ignore()`d (real FK is `Ticket.SourceAuditAnswerId`) — never add a column for it.
7. **Audits are all-or-nothing** and can only be started from the Supervisor's own Visit on its exact `ScheduledDate` (`SubmitAuditCommandHandler` re-validates). `SupervisorBranch` is no longer enforced anywhere.
8. **PDF (QuestPDF, in-process — no headless browser; the shared host cannot run one):** never use `AutoItem()` for variable-length text (throws `DocumentLayoutException`); `Padding()` + `PaddingHorizontal()` stack — use `PaddingVertical().PaddingHorizontal()`; pass explicit heights to `EnsureSpace()`; QuestPDF SVGs cannot render text. Report colors in `audit-report-design-b.css` and `AuditPdfService` must stay in sync.
9. **Licenses to keep in mind:** QuestPDF and SixLabors.ImageSharp run under revenue-limited community licenses (self-certified). The seeded dev fallback password is a placeholder — change before any shared environment. JWT packages/settings are unused scaffolding (auth is cookie-based).
10. Match surrounding code: MVC actions with `[ValidateAntiForgeryToken]` on POSTs, `ErrorMessages` lists on view models for form errors, Arabic user-facing strings.
11. **Localization (2026-09-27, Arabic default + English):** new UI text goes through `@L["النص العربي"]` in views (JS strings in views: `@Json.Serialize(L["..."].Value)`) / `UiText.T("...", args)` in C#, with the English added to `Resources/SharedResource.en.resx`. User-entered names: `UiLanguage.Pick(Name, NameEn)` in memory, `(UiLanguage.IsEnglish && x.NameEn != null ? x.NameEn : x.Name)` inside EF queries. Text that gets *stored* (notifications, comments) stays Arabic. PDF sides go through `PdfDirection` (`AlignStart/AlignEnd`), never raw `AlignLeft/Right`. Only `CurrentUICulture` switches, never `CurrentCulture`. Details: `MemoryClaude/ui-layout.md` → "Localization".

## MemoryClaude index — read the file when the task touches its area

- `MemoryClaude/current-state.md` — **Read first for any non-trivial change.** Verified current tables of roles, entities/enums, migrations, controllers, and policies, plus the list of stale/contradicted older notes.
- `MemoryClaude/architecture.md` — When touching layer boundaries, MediatR/validation, EF/Infrastructure, scoring or ticket-generation business rules, or the resource-oriented controller + policy + `IBranchAccessService` design.
- `MemoryClaude/known-issues.md` — When debugging DB schema drift ("Invalid column name", `SqlNullValueException`) or checking open caveats before relying on a feature.
- `MemoryClaude/admin-resources.md` — When working on Branches, Employees, Supervisors, Departments, manager assignment, role→department mapping, or the SystemAdmin role.
- `MemoryClaude/tickets.md` — When working on tickets: assignment, resolve/approve/reopen workflow, due dates, invoices, creation vs resolution attachments.
- `MemoryClaude/visits-audits.md` — When working on Visits (scheduling, recurrence, calendar), the audit-taking flow, or timezone/`AppClock` behavior.
- `MemoryClaude/questions-templates.md` — When working on questions, categories, templates, Count questions/scoring, severity, or question numbers (Q001).
- `MemoryClaude/audit-report-pdf.md` — When working on the audit report page, PDF export, photo thumbnails, or PDF pagination/diagnostics (includes the full history of abandoned approaches).
- `MemoryClaude/notifications-tasks.md` — When working on notifications (header bell), department tasks (WorkTask), the "مهامي" inbox, or who a ticket's Handler is.
- `MemoryClaude/dashboards.md` — When working on `DashboardController` pages (Index, BranchHome, SupervisorHome, BranchesOverview) or charts.
- `MemoryClaude/ui-layout.md` — When working on `_Layout.cshtml`, the sidebar/navigation, theme/CSS, mobile layout, RTL alignment, or localization (Arabic/English).
- `MemoryClaude/assessments.md` — When working on Employee Assessments (التقييمات): exam question bank, exams/builder, assignments + recurrence/reminders, attempts/grading/auto-submit, «تقييماتي», QM results, audit-link hints.
- `MemoryClaude/maintenance-module-plan.md` — When working on the Maintenance module («الصيانة»): work orders, assets, suppliers, quotations, maintenance invoices, SLA, budget, maintenance reports. **All 5 phases built 2026-10-06 (not verified, migrations not applied) — GO-LIVE CHECKLIST at the end of the file.**
- `MemoryClaude/permissions.md` — When touching roles, policies, positions, the permission matrix, the hierarchy or who may administer departments/employees/branches/ticket types. Plan + decisions + phase status, catalog, seeded matrix, role-name dependency list (2026-10-10; phases 0–6 built, not run — scope, hierarchy resolver `IHierarchyResolver`, escalation, «فروعه» routing).
- `MemoryClaude/coffee-calibration.md` — When working on Coffee Calibration («معايرة القهوة»): beans, standard recipes, shift sessions/entries, the evaluator + rating rule, the branch/network pages, the BranchHome card (2026-10-13, phase 1, not run).
- `MemoryClaude/CLAUDE.backup.md` — The untouched pre-split original (2026-09-26); only for checking that nothing was lost.

## Employees «إضافة موظف» page — 2026-10-09, NOT run

**SystemAdmin is never assignable from the UI (DB only; `EmployeesController.AssignableRoles`, enforced in Create/Update).** `Employees/Create` + `Edit` share `_DepartmentRolePicker` (department type → only its roles; Edit locks the role for self/SystemAdmin/branch manager). `GET Employees/Create` is now its own page (pick department type → only its roles (fixed mapping, `RoleDepartmentMapping`), live summary, 4 steps); same POST/field names; errors re-render Create, success → Index modal. Details: `MemoryClaude/admin-resources.md` → "2026-10-09".

## Home landing page (رقيب) — 2026-10-01

`Home/Index` is now a standalone dark landing page (`Layout = null`, own Tailwind/Lucide/Alexandria `<head>`, always dark). `HomeController` is `[AllowAnonymous]`; its new `Start()` (used by "ابدأ الآن" and "دخول المنصة") sends anonymous users to Login and signed-in users to their role screen via `Services/LandingPage` (2026-10-09: by permission, was `RoleLandingPage` by role), shared with `AccountController.Login`. Details + verification status: `MemoryClaude/ui-layout.md` → "2026-10-01 — Home landing page (رقيب)".

## Grading score click — 2026-10-03

On `AssessmentResults/Grade`, a score-button click saves that rubric item immediately through `SaveGradeItem` (AJAX/JSON, antiforgery header). The badge, running total, «متبقي», the parts-list dots and the «اعتماد» button now update in place. The page jump came from the `sr-only` radio escaping the scrolling `<main>`, fixed with `.as-grade-step { position: relative; }`. Details + verification status: `MemoryClaude/assessments.md` → "2026-10-03".

## Assessment result report PDF — 2026-10-03

`GET AssessmentResults/{attemptId}/Report` (`ManageAssessments`) downloads a one-page A4 «ملخص تنفيذي» PDF. It is drawn by QuestPDF in `Services/AssessmentReportPdfService` from `Services/AssessmentReportBuilder` (all the calculations, plus the file name `تقييم {name} {exam date}.pdf`). It replaced the same day's HTML print view. The QuestPDF Community license is now set once at the top of `Program.cs`. Cairo comes from `Fonts/report` via `AuditPdfFonts`. Company name/logo/watermark: `CompanySettings` first, then appsettings `Company` (`CompanyOptions`). `wwwroot/img/company-logo.png` is a placeholder. Details + verification: `MemoryClaude/assessments.md` → "2026-10-03 — Result report is now a direct PDF download".

## Visit submit logout / data-loss fix (2026-10-06)

Cause (most likely): Data Protection keys weren't persisted → an IIS recycle made the auth cookie + antiforgery token unreadable → 302 Login → POST lost. Fix: keys persisted (`Program.cs`, `App_Data/DataProtection-Keys`, override `DataProtection:KeysPath`, gitignored; first deploy logs everyone out once); `AccountController.KeepAlive`; `AuditsController.Create` answers JSON to XHR; `Audits/Create.cshtml` keep-alive ping + expired-session banner + localStorage answer autosave + fetch submit that never loses the form. Build 0/0; real signed-in submit **not verified**. Details + checklist: `MemoryClaude/visits-audits.md` → "2026-10-06".

## MaintenanceManager security fix + maintenance plan decisions — 2026-10-06

`MaintenanceManager` is no longer in `fullAdminRoles` and has no full branch access (`BranchAccessService`). **2026-10-07: it also lost `ViewTickets` + `ResolveTickets`** — see the last section. Details: `MemoryClaude/admin-resources.md` → "2026-10-06". The user's maintenance decisions (branch «تم الاستلام» → QM/Ops close; QM or Ops (first wins, 2026-10-07) approves every quotation/invoice, Ops alone marks paid; SAR + 15% VAT): `maintenance-module-plan.md` section 5.

## Maintenance module («الصيانة») — all 5 phases built 2026-10-06, NOT verified

**Status:** build 0/0. Five migrations (the 5th added 2026-10-07), **not applied anywhere**. The app was not run (production config). Everything — decisions, metric and recommendation rules, smoke tests, the «فريق الصيانة» retirement steps (5.4) and the **GO-LIVE CHECKLIST** — is in `MemoryClaude/maintenance-module-plan.md`.

**SQL scripts — apply in this order:**
1. `AddMaintenanceFoundation.sql`
2. `ExtendInvoicesForMaintenance.sql`
3. `AddMaintenanceBudgetsAndSettingsLog.sql`
4. `AddSlaComplianceTarget.sql`
5. `AddDepartmentSystemFlags.sql` (2026-10-07 — department flags + `WorkOrders.IsBackfilled`; PRINTs which flags it set by name)
6. `AddTicketTypeMaintenanceFlag.sql` (2026-10-08 — `TicketTypes.IsMaintenance`)

**Flow:**
- A ticket created with a department whose `IsMaintenance = 1` («الصيانة») gets a `WorkOrder` (`IWorkOrderService`). Its stages are: 1 received → 2 assessment (an explicit asset choice is required) → 3 quotations/nominate or «بدون تكلفة» → 4 Ops approval → 5 execution → 6 after photos (= ticket Resolution attachments) + invoice → 7 BranchManager confirms (`MaintenanceConfirmations`) → 8 QM/Ops close via the existing `Tickets/Approve`/`Reopen`, allowed only at stage 8 for work-order tickets.
- «حل التذكرة» is blocked for work-order tickets.
- Ticket status mapping: InProgress from stage 2; Resolved at 7–8. There is no new TicketStatus — lists show the work-order stage instead.

**Policies:**
- `ViewMaintenance` — Maintenance, Ops, QM, CEO (CEO read-only).
- `ManageWorkOrders` — MaintenanceManager.
- `ApproveMaintenanceSpend` — **Ops or QM** (2026-10-07; first decision wins, the second is refused). `ManageMaintenanceFinance` — **Ops only** (paid, settings, budget).
- `ConfirmMaintenanceWork` — BranchManager + branch checks.
- The MaintenanceManager never approves, confirms or closes.

**Pages:** `MaintenanceHome` (the MaintenanceManager's landing page), `WorkOrders`, `MaintenanceApprovals`, `MaintenanceInvoices` (extends the existing `Invoices` table; `InvoiceStatus.Approved` = 0, so old invoices stay Approved), `MaintenanceBranches`, `MaintenanceReports` (CSV + browser print-to-PDF), `MaintenanceSettings`, `Assets`, `Suppliers`.

**Shared rules:**
- **Every maintenance number comes from `Services/MaintenanceMetricsService`.** Never recompute a metric elsewhere.
- Money only through `MaintenanceText.Money` (currency + VAT from the `MaintenanceSettings` row) — never hard-code «ر.س»/«ج.م».
- Stored texts (logs, notifications) stay Arabic.
- **Fixed layout (2026-10-06):** maintenance pages always render every section in its design place. With no data they show 0, «—» or a short message, never invented numbers; only permission-based elements are hidden. Dev-only demo data: `Persistence/MaintenanceDemoSeeder.cs` (`--seed-maintenance-demo=true`, Development + local, non-appsettings DB only) — the command is in the plan file.
- «تقرير جاهز» = `NotificationEntityType.MaintenanceReport`, created lazily from `SidebarDataService`, once per user per period.
- **Shared home header (2026-10-06):** `Views/Shared/_HomeHeader.cshtml` (`HomeHeaderModel`) is the greeting + KPI header of BranchHome and the Maintenance home — every new role home must use it.

## Department flags + work-order backfill — 2026-10-07, NOT verified

- **Departments are never found or created by name.** «دور القسم في النظام» (`IsMaintenance`/`IsOperations`/`IsQuality`; one department per flag, one flag per department) is set on the Departments screen; `RoleDepartmentMapping.ResolveAsync` maps role → flag; no flagged department → employee saved without one + warning.
- **Warnings** (`IDepartmentSetupService`) on Departments/Index and the maintenance home when no active «قسم صيانة», no manager on it, or a MaintenanceManager manages an unflagged department.
- **«إنشاء أوامر العمل الناقصة»** `WorkOrders/Backfill` → `ConfirmBackfill` (`BackfillWorkOrders` = QM + Ops): Open/InProgress/Reopened maintenance tickets without a work order → stage 1, `IsBackfilled`, SLA from now.
- Migration `AddDepartmentSystemFlags` (`sql/AddDepartmentSystemFlags.sql`, not applied). Runbook: `maintenance-module-plan.md` §5.4; details: same file → "2026-10-07".

## Sidebar + MaintenanceManager without tickets — 2026-10-07, NOT run

- **Sidebar is data-driven:** one definition `Services/SidebarNavigation.cs` (groups → items, each with its page's policy, active-match rule, badge) rendered by `Views/Shared/_SidebarNav.cshtml` for every role. Add new pages there, never as hard-coded links in `_Layout`. Collapsible groups (state in localStorage), badge sums on collapsed groups, single-item groups render as plain links; » = 72px icon rail with flyouts. Details + per-role grouping: `ui-layout.md` → "2026-10-07".
- **QM + Ops can open tickets manually** (`CreateTickets`): same `Tickets/Create` form + a required «الفرع» picker (`branchId`, active branches); same work-order path; «أنشأها: name · role» on details. Details: `tickets.md` → "2026-10-07".
- **MaintenanceManager has no ticket pages:** removed from `ViewTickets` + `ResolveTickets`; ticket info (date, status, severity, due, status log, photos) is on `WorkOrders/Details`; its ticket notifications point to the work order; «مهامي» card (its Pending WorkTasks) on the maintenance home. Details + checklist: `notifications-tasks.md` → "2026-10-07".

## Operations Manager home + «صندوق القرارات» — 2026-10-08, NOT run

- Ops lands on `Dashboard/Index` as before, now rendered as `Views/Dashboard/OperationsHome.cshtml` (`Services/OperationsHomeService`; design `docs/design/operations-manager/home-mockup.html`). Shared header partial; every maintenance number via `IMaintenanceMetricsService` (new: `AwaitingQuotations/AwaitingInvoices/ApprovedUnpaidInvoices`, `ApproverDecisionHoursAsync`, `MonthEndProjection`).
- «صندوق القرارات» = `Views/Shared/_DecisionInbox.cshtml` + `IDecisionInboxService`: tabs per policy (quotes/invoices = `ApproveMaintenanceSpend`, close = `ValidateTickets`, pay = `ManageMaintenanceFinance`). Lists only — buttons post to the existing actions (guards unchanged). Also on the QM home in place of «تذاكر بانتظار اعتمادك».
- Shared extractions: `ClosureQueue.AwaitingClosure`, `MyTasksQuery`. No policy/route changes. Details + checklist: `MemoryClaude/dashboards.md` → "2026-10-08".

## Image lightbox — 2026-10-08, NOT run

One site-wide viewer: `wwwroot/js/lightbox.js` + `css/lightbox.css`, loaded by `_Layout` and `_ExamLayout` (`Views/Shared/_LightboxScript.cshtml`). **Every new image/thumbnail must use `data-lightbox`** (+ `data-lightbox-group`, `data-lightbox-caption`); non-image URLs (PDF) on a `data-lightbox` link keep opening normally. Views + groups: `MemoryClaude/ui-layout.md` → "2026-10-08".

## Maintenance-type tickets auto-routed — 2026-10-08, NOT run

`TicketType.IsMaintenance` («نوع صيانة», one type, set on TicketTypes; never by name). Audit tickets of that type → `IsMaintenance` department at creation + work order via `ITicketWorkOrderHook` (= `AttachIfMaintenanceAsync`, same save). Tickets/Create pre-selects the department client-side only; server saves what was posted. Unrouted ones → `IDepartmentSetupService` warning. Details: `MemoryClaude/tickets.md` → "2026-10-08".

## ⚠ TEMPORARY: «إعادة الزيارة» — 2026-10-09, NOT run

Switch `CompanySettings.AllowAuditRevisit` (default off; card on `Dashboard/Admin`, `ToggleAuditRevisit` = QM + SystemAdmin). On: a supervisor's own completed visit → `Audits/Revisit` (same `Create.cshtml`, pre-filled) → `ResubmitAuditCommand` overwrites the same audit in one Serializable transaction, deletes the old untouched tickets/work orders and recreates them through the normal submit path. Exception to rule 7 while on. **Also the QualityManager on any visit (`RevisitAnyVisit`, button on `Audits/Details`) — saved in the supervisor's name, `UpdatedBy` = QM.** Blocked rules: `Application/Audits/AuditRevisitRules`. SQL `sql/AddAuditRevisitSwitch.sql` (after `AddTicketTypeMaintenanceFlag.sql`, not applied). Details + removal steps: `MemoryClaude/visits-audits.md` → "2026-10-09".

## Count-question scoring rule — 2026-10-09, NOT run

Count deduction = 0 / **W (weight) for count 1** / min(count × U, M) for ≥ 2 — **only in `Application/Audits/CountQuestionScoring`** (submit + «إعادة الزيارة» share it). Stored per answer in `AuditAnswers.CountDeduction` (new nullable column, `sql/AddAuditAnswerCountDeduction.sql` after `AddAuditRevisitSwitch.sql`, not applied). The report shows the stored value + «الخصم: 3 × 10 = 30» pill (web + PDF); NULL (older) rows are explained with `CalculateLegacy`, never re-scored. Question validation: U × 2 ≥ W and W ≤ M. Count questions never enter the % denominator. Details + check SELECT: `MemoryClaude/questions-templates.md` → "2026-10-09".

## «زيارة مجمّعة» (group visits) — 2026-10-09, NOT run

`VisitGroup` + `Visit.VisitGroupId`: one branch/date (+ recurrence as a unit), ≥ 2 rows «القالب ← المفتش», each a normal Visit part. Score **only** in `Application/Audits/GroupVisitScoring` (pooled weights, same `AuditScoreFormula` as a single audit), stored by `Visits/VisitGroupResults`. **Every score aggregate reads `Application/Audits/ScoredResults`** (a closed group = one result, parts never count) — never `Audits.Scored()` directly. Page/PDF `VisitGroupsController` (`ViewAnyVisit`; close/reschedule = `DecideVisitGroups`, QM). SQL `sql/AddVisitGroups.sql` (after `AddAuditAnswerCountDeduction.sql`, not applied). Details + smoke test: `MemoryClaude/visits-audits.md` → "2026-10-09 — Group visits".

## UI theme v2 — Raqib Espresso (2026-10-12, NOT run)

- **One source of truth:** the `--rgb-*` variables at the top of `site.css` (light on `:root`, dark on `html.dark`; was `data-theme`). Changing the palette later = edit those variables only. Views use tokens only (`[rgb(var(--rgb-…))]` or the semantic Tailwind names in `Views/Shared/_ThemeHead.cshtml`) — no raw hex, no `dark:` colour overrides.
- `_ThemeHead` (both layouts): before-paint theme script (localStorage `raqib-theme`, else the OS setting), Tailwind config, fonts (IBM Plex Sans Arabic body, Amiri 700 = `font-display` headings). The toggle lives in `site.js` and fires `raqib:themechange` (charts redraw).
- **Orange (`--rgb-accent-600`) = primary actions only**, text `--rgb-on-accent` (never white). The sidebar is **cream in light mode** (`--side-bg`) and espresso in dark mode, gold active item, no orange; logo pair `raqeeb-logo-onlight/ondark.png` + tagline. Navy = table headers, avatars, active filters, h2.
- Mapping: good/low/resolved → success, mid/medium/in-progress → warning, bad/high/rejected → danger, open = accent outline, reopened = accent text, closed = muted.
- Greeting card = navy gradient + orange ring (**supersedes the 2026-10-04 greeting-card standard**).
- Full token tables, contrast ratios, the «يحتاج قرارك» badge change and the "needs data" list: `MemoryClaude/ui-layout.md` → "2026-10-12".

## «المهام» Trello board — 2026-10-12 (phase 1, smoke-tested on a DB copy)

- Columns = `WorkTaskStatus` (Pending / **InProgress = 2** / Done). "Open task" = `Application/Tasks/WorkTaskQueries.OpenTasks` (not Done, not archived) — never `Status == Pending`.
- Status changes only through `ITaskCompletionService` (button, drag and «نقل» alike); recipient rules only in `ITaskRecipientResolver`; access/boards/order in `ITaskBoardService`; uploads in `ITaskAttachmentService` (private `App_Data/uploads`, served by `Tasks/AttachmentDownload`).
- SQL `sql/AddTaskBoard.sql` after `AddQuestionTaskTrigger.sql` (`sqlcmd -I`; applied on the dev DB only). «شخص» = one or several people (one copy each). Rest of phase 2 (real/shared boards, templates, @-mentions, calendar) — ask first. Details: `MemoryClaude/notifications-tasks.md` → "2026-10-12".
- **2026-10-13 (NOT run on SQL Server): own columns on «مهامي».** `TaskColumn` per user, each with a kind (= the status of its cards); columns only through `Services/TaskColumnService` (`Resolve` = a card's column); ≥ 1 per kind, max 10, delete moves cards to the same kind. Other boards keep one column per status. SQL `sql/AddTaskColumns.sql` after `AddTaskBoard.sql` (`sqlcmd -I`, not applied). Details: `notifications-tasks.md` → "2026-10-13 — Own columns".

## «لوحة المدير التنفيذي» (executive / CEO home) — 2026-10-13, smoke-tested on a DB copy

- `Dashboard/Index` for ViewExecutiveDashboard without the quality/operations dashboard → `Views/Dashboard/ExecutiveHome.cshtml` (`Services/ExecutiveHomeService`, `?tab=summary|map&range=week|month|quarter|year&city=`). Read-only. The old `Index.cshtml` is deleted.
- **One formula each:** the network score = `Services/NetworkScoreSnapshots` (shared with the QM compliance card); top violations + resolution time = `Services/NetworkQueries`; company name = `CompanyOptions.ResolveNameAsync`; bands = `ScoreRating.GreenFrom/AmberFrom`.
- «مراقبة الفروع» is hidden in the executive sidebar (`NavItemDef.AlsoAnyOf`); the route is unchanged. «تصدير PDF» = follow-up. Details: `MemoryClaude/dashboards.md` → "2026-10-13".


## «التذاكر» page — filters without a reload (2026-10-13, smoke-tested on a DB copy)

- One filter model `Models/TicketsFilter` (query string; old `?severity=` / `?openOnly=` mapped in `Normalize`) and **one query `Services/TicketListQuery`** (scope Where unchanged, then the filters; row actions = `SetActions`, which «بانتظار قراري» reuses). Numbers: `Services/TicketStatsService` (resolution time = `NetworkQueries`).
- `Index` = full page; `Results` / `Stats` = the two partials swapped by `wwwroot/js/tickets-index.js` (replaceState, AbortController, session banner); `Preview/{id}` = side panel, same access check as Details. Actions post a local `returnUrl` (same filtered list). Details + definitions: `MemoryClaude/tickets.md` → "2026-10-13".

## Coffee Calibration — Phase 1 («معايرة القهوة», 2026-10-13, NOT run)

- **Entities:** `CoffeeBean`, `CoffeeRecipe` (targets + tolerances, optional time range / rest window), `CalibrationSession` (Branch + `BusinessDate` + `CalibrationShift`, unique; barista, `WaterTdsPpm` = **water** TDS «أملاح المية»), `CalibrationEntry` (one per recipe per session; values, computed ratio/roast age, Suggested vs Result + `OverrideNote`, `OutOfRangeFields`/`WarningFields`, **snapshot of the recipe targets** — recipe edits never rewrite history). Migration `AddCoffeeCalibration` → `sql/AddCoffeeCalibration.sql` (after `AddTaskColumns.sql`, `sqlcmd -I`, includes the grants data step; **not applied**; restart after it — permission cache).
- **One place each:** judging = `Application/Calibrations/CalibrationEvaluator` (the form's `wwwroot/js/coffee-calibration.js` only mirrors it — keep in sync); rating = `CalibrationRating`; numbers = `Services/CalibrationStatsService` (always `IBranchAccessService`-scoped); labels = `Services/CalibrationText`.
- **Policies (catalog keys, group «معايرة القهوة»):** `ViewCalibrations` (BM Branches, QM All), `SubmitCalibrations` (BM), `ManageCoffeeRecipes` (QM). Routes: `Calibrations/Index?branchId&month=yyyy-MM&filter`, `Create`, `Edit/{id}`; `CoffeeRecipes/Index|Create|Edit|Update|ToggleActive`. Sidebar «معايرة القهوة» + «الإدارة → الوصفات القياسية»; BranchHome card = `CoffeeCalibrationToday` view component.
- **Config:** `CoffeeCalibration` (WaterTdsMin/Max/TargetPpm 75/250/150 = SCA water, HighWasteGrams 100, ExcellentPassRate 0.85, GoodPassRate 0.70, ExcellentMaxMonthlyWaste 100, GoodMaxMonthlyWaste 200).
- **Decisions:** multi-bean sessions; recipe snapshot per entry; past days locked server-side (Edit POST → 403); system suggests Pass/Fail, BM may override with a required note; no refractometer in branches → beverage TDS / EY % / sensory scores intentionally not modelled. Out of scope (extension points only): tickets on fails, high-waste notifications, warehouse hand-over, Excel export, machine/grinder tracking.
- **Smoke test (not done yet):** 1) QM edits a recipe and sets a time range and rest window 2) BM logs a session with 3 beans, one out of range → suggested Fail with the right hint 3) overriding the result without a note is rejected 4) the same shift can't be logged twice 5) a past-day edit POST returns 403 6) BM cannot open another branch's page via `?branchId` 7) QM ranking is sorted by pass rate and ratings match the rule. Details + files: `MemoryClaude/coffee-calibration.md`.
