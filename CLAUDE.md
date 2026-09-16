# CLAUDE.md — BranchAudit

Reference notes for working on this codebase in future sessions. Written after a full review of `BranchAudit.sln` and its four projects on 2026-09-14; updated the same day after converting the WebApi UI from Razor Pages to MVC (Controllers + Views).

## What this system does

BranchAudit tracks **supervisor visits to bank/retail branches**. A Supervisor visits a branch, fills out a checklist ("Audit") against a template of weighted questions, and submits it in one shot. Negative answers can auto-generate **Tickets** (issues for the branch to fix), with severity that escalates the more often the same problem recurs at that branch. A Branch Manager works the tickets for their branch; a Quality Manager owns the question templates and sees a cross-branch dashboard.

The UI is server-rendered **ASP.NET Core MVC** (Controllers + Views) in Arabic (RTL layout) — originally built as Razor Pages, converted to MVC on 2026-09-14 (see "WebApi layer notes" below). Code comments explaining business rules are also written in Arabic; identifiers, types, and structural comments are in English.

## Solution layout

```
BranchAudit.sln
src/
  BranchAudit.Domain/          # Entities, enums — zero external dependencies
  BranchAudit.Application/     # CQRS use cases (MediatR), validation, interfaces
  BranchAudit.Infrastructure/  # EF Core, ASP.NET Identity, file storage, DI wiring
  BranchAudit.WebApi/          # MVC UI (Controllers + Views + Models) + one API controller, composition root
```

Standard Clean Architecture dependency direction: `Domain ← Application ← Infrastructure ← WebApi`. `Application` depends only on `Domain` and defines interfaces (`IApplicationDbContext`, `ICurrentUserService`, `IFileStorageService`) that `Infrastructure` implements — Application never references Infrastructure or EF Core's runtime, only the EF Core abstractions package for `DbSet<T>` in its interface.

Target framework: **.NET 8** across all four projects. `Nullable` and `ImplicitUsings` enabled everywhere.

## Domain model

Entities (in `Domain/Entities`), all inheriting `BaseEntity` (int `Id` + `CreatedAt`/`CreatedBy`/`UpdatedAt`/`UpdatedBy`) except the two pure join/detail tables noted:

- **Branch** — a physical branch. Has `Code`, `Address`, `City`, `IsActive`.
- **SupervisorBranch** *(no BaseEntity)* — join table assigning a Supervisor (Identity user id, kept as a plain string FK so Domain has no Identity dependency) to the branches they're responsible for. Unique index on `(SupervisorId, BranchId)`. Models a one-Supervisor-to-many-Branches relationship (a supervisor can be linked to several branches; nothing stops a branch having more than one supervisor row either, but the UI's only entry point — `QualityManagerController`'s Supervisors admin, see below — always edits it from the supervisor side). Manageable from the UI as of 2026-09-14 (see "Admin: Supervisors + branch assignment" below) — before that it could only be populated by hand/seeding.
- **AuditTemplate** → **AuditCategory** → **AuditQuestion** — the checklist hierarchy. Categories are for display/reporting grouping only and carry no weight of their own.
- **AuditQuestion** — carries `Weight` (decimal, default 1), `IsTicketTrigger`, `DefaultTicketTypeId`/`DefaultSeverity`, `RequiresPhotoOnNegative`, `IsActive`.
- **Audit** — one supervisor visit: `TemplateId`, `BranchId`, `SupervisorId`, `VisitDate`, `SubmittedAt`, `TotalScore` (decimal 0–100, computed once at submission).
- **AuditAnswer** — one answer to one question within an Audit. `IsChecked` (true = Yes/positive), `Notes`, `OccurrenceCount` (set only for negative answers — see scoring below), optional `GeneratedTicket`.
- **AuditAnswerAttachment** — photo URLs attached to a negative answer.
- **AuditCategoryScore** — denormalized per-category score, stored at submission time for display only; does **not** feed into `Audit.TotalScore`.
- **TicketType**, **Ticket** — Tickets can be auto-generated (`CreatedManually = false`, linked via `SourceAuditAnswerId`) or opened manually by a supervisor. `Severity` (Low/Medium/High) and `Status` (Open/InProgress/Resolved/Reopened/Closed/Rejected — `Resolved`/`Reopened` added 2026-09-15, see "Ticket resolve/validate workflow" below) are enums stored as strings.
- **ApplicationUser** (in `Infrastructure/Identity`, extends `IdentityUser`) — adds `FullName`, `IsActive`, and `ManagedBranchId` (set only for BranchManager users — a manager is scoped to exactly one branch). Its FK is configured in `ApplicationUserConfiguration` (`HasOne<Branch>().WithMany().HasForeignKey(u => u.ManagedBranchId).OnDelete(DeleteBehavior.Restrict)`). Until 2026-09-15 nothing in the UI ever *set* this field outside manual seeding — see "Admin: Employees + branch-manager assignment" below for the admin screens that now populate it.

### Roles

`Domain.Enums.UserRole`: `Supervisor`, `BranchManager`, `QualityManager`. These are seeded 1:1 as ASP.NET Identity roles (`DbSeeder`) using `Enum.GetNames<UserRole>()`, so `[Authorize(Roles = "Supervisor")]` etc. work directly off the enum names. There's no custom claims/policy layer beyond standard Identity role checks.

## Key business rules

**Audits are all-or-nothing.** `SubmitAuditCommandHandler` requires every active question in the template to have an answer before it will save anything — there is no partial/draft save, by design (see comments in `Audit.cs` and the handler).

**Scoring.** `Audit.TotalScore = (sum of weights of positively-answered questions) / (sum of all question weights) * 100`, rounded to 2 decimals. Per-category scores are calculated the same way but are purely informational (`AuditCategoryScore`) and never roll into the overall score.

**Ticket auto-generation and severity escalation.** When a question has `IsTicketTrigger = true` and gets answered "No", a `Ticket` is created automatically. Severity is based on how many times *that question* has been answered negatively *for that branch* (including the current submission): 1st occurrence → Low, 2nd → Medium, 3rd+ → High — but if the question's own `DefaultSeverity` is higher than the computed value, the higher one wins (`SubmitAuditCommandHandler.CalculateSeverity`).

**Mandatory photo evidence.** If a question has `RequiresPhotoOnNegative = true`, a "No" answer without at least one photo URL fails validation server-side (not just UI-side).

**Ticket ↔ AuditAnswer relationship.** The real FK lives on `Ticket.SourceAuditAnswerId` (configured as a 1-to-0/1 in `TicketConfiguration`). `AuditAnswer.GeneratedTicketId` is the same relationship viewed from the other side and is explicitly `.Ignore()`d by EF (`AuditAnswerConfiguration`) — it's just a convenience property synced in code, not a real column. Don't add a migration expecting that column to exist.

**Supervisor/branch scoping is enforced server-side**, not just hidden in the UI: `SubmitAuditCommandHandler` checks `SupervisorBranches` before accepting a submission; `SupervisorController.AuditReport` returns `Forbid()` if a supervisor requests another supervisor's report; `BranchManagerController` scopes every query through the manager's own `ManagedBranchId`.

## Application layer conventions

- **MediatR** for use cases, but so far there's exactly one command: `Audits/Commands/SubmitAudit/` (Command, Handler, Validator, Dto, Result — one folder per use case is the intended pattern going forward).
- **FluentValidation** validators run automatically via `ValidationBehavior<TRequest,TResponse>`, a `MediatR` pipeline behavior registered in `Application/DependencyInjection.cs`. Validation failures throw `ValidationAppException` (dictionary of property → messages), which controllers/pages catch and turn into `BadRequest` / `ErrorMessages` respectively.
- `ICurrentUserService` wraps `HttpContext.User` claims (`NameIdentifier`, `Role`) so Application code never touches `HttpContext` directly.

## Infrastructure layer notes

- EF Core 8 + SQL Server (`Microsoft.EntityFrameworkCore.SqlServer`). `ApplicationDbContext : IdentityDbContext<ApplicationUser>, IApplicationDbContext`. Entity configurations are split per-entity under `Persistence/Configurations` and auto-applied via `ApplyConfigurationsFromAssembly`.
- **No `Migrations` folder exists yet in the repo** — the database is created/updated purely via `db.Database.MigrateAsync()` at startup in `Program.cs`, but no initial migration has been generated. This needs `dotnet ef migrations add InitialCreate` before the app can actually run against a real database.
- `BranchAudit.Infrastructure.csproj` is **not** a Web SDK project, but pulls in `Microsoft.AspNetCore.App` via `<FrameworkReference>` specifically so it can use `IHttpContextAccessor` and `IWebHostEnvironment` (used by `CurrentUserService` and `LocalFileStorageService`) without being a full web project.
- File storage is abstracted behind `IFileStorageService`; the only implementation is `LocalFileStorageService`, which saves under `wwwroot/uploads/audit-attachments` with GUID-randomized filenames and returns a relative URL. Swapping to blob/S3 storage later just means adding a new implementation and changing the DI registration in `Infrastructure/DependencyInjection.cs`.

## WebApi layer notes

> **Superseded 2026-09-15**: the bullet immediately below describes the *role*-organized
> controllers (`SupervisorController`/`BranchManagerController`/`QualityManagerController`)
> as they existed through 2026-09-14. As of 2026-09-15 the UI is organized by *resource*
> instead — see "Resource-oriented controllers (2026-09-15)" further down for the current
> controller list, and treat this bullet as history explaining how we got here.

- **MVC (Controllers + Views) is the UI**, organized by role: `Controllers/HomeController`, `AccountController` (login/logout/access-denied), `SupervisorController` (select branch, create audit, history, audit report), `BranchManagerController` (tickets), `QualityManagerController` (dashboard, question/template admin). Each role controller is class-level `[Authorize(Roles = "...")]`-gated; `Home`/`Account` are open. Views live under `Views/{Controller}/{Action}.cshtml`; input/display models that used to be nested classes on each `PageModel` now live in `Models/*ViewModels.cs` (one file per former Pages folder: `AccountViewModels.cs`, `SupervisorViewModels.cs`, `BranchManagerViewModels.cs`, `QualityManagerViewModels.cs`).
- **This was Razor Pages until 2026-09-14**, converted to MVC at the user's request. Behavior was preserved 1:1 (same routes' role gating, same server-side validation, same scoring/ticket logic — none of that lives in the UI layer anyway). A few routing shapes changed as a side effect of the conversion: `AuditReport` keeps its old path style (`/Supervisor/AuditReport/{auditId}`) via an explicit `[HttpGet("...")]` attribute route on that one action, but ticket-closing (`BranchManagerController.CloseTicket`) and the Quality Manager admin actions (`CreateTemplate`/`CreateTicketType`/`CreateCategory`/`CreateQuestion`) now take their route values as query-string parameters instead of Razor Pages' `?handler=` syntax — functionally equivalent, visibly different URLs. POST actions carry explicit `[ValidateAntiForgeryToken]`, since MVC (unlike Razor Pages) doesn't apply that automatically.
- **The conversion has not been verified with an actual build.** It was done from a cloud sandbox with no NuGet registry access (`api.nuget.org` blocked by org egress policy), so `dotnet build`/`dotnet restore` could not be run there. Treat the MVC layer as unverified until it's actually been built locally — check for compile errors before assuming this refactor is done.
- **The old `Pages/` folder may still be present.** The sandbox that did the conversion had no shell access to delete files on the dev machine, only write access — so unless someone has deleted `src/BranchAudit.WebApi/Pages` since, it's still sitting alongside the new `Controllers`/`Views`/`Models` folders as dead code. Delete it if it's still there; it's inert (nothing registers Razor Pages anymore in `Program.cs`) but confusing to navigate around.
- Auth is **cookie-based** (`ConfigureApplicationCookie`, login path `/Account/Login`), not JWT, despite the `Microsoft.AspNetCore.Authentication.JwtBearer` package being referenced. The JWT settings in `appsettings.json` and the package reference are unused scaffolding, explicitly commented as "kept in case we later add a separate Angular front-end" — don't assume JWT auth is wired up anywhere.
- There is one API controller, `AuditsController` (`POST /api/audits`, `[Authorize(Roles = "Supervisor")]`), which sends the same `SubmitAuditCommand` used by `SupervisorController.CreateAudit`. Note that `SupervisorController.CreateAudit` currently calls `_mediator.Send(...)` **directly** rather than going through this controller — the controller looks like it's there for a future SPA/mobile client rather than being used by the current UI. Worth confirming with the team whether both paths should be kept in sync.
- Swagger/OpenAPI (`Swashbuckle`) is only enabled in `Development`.
- DB migration + seeding (`DbSeeder`) run automatically on startup, inside `Program.cs`. Seeding creates the three roles and a single default Quality Manager (`Seed:QualityManagerEmail` / `Seed:QualityManagerPassword` config, falling back to a hardcoded dev default — **treat that fallback password as a placeholder to change before any shared/deployed environment**).

## UI theme (2026-09-14)

`Views/Shared/_Layout.cshtml` and every view under `Views/` were restyled to a dark, Tailwind-based theme, adapted from a client-supplied HTML template ("KABO SOP" — an unrelated F&B audit dashboard demo, same domain shape as this app). Notes for future sessions:

- **Tailwind is loaded via CDN** (`cdn.tailwindcss.com`) directly in `_Layout.cshtml`, plus a small inline `tailwind.config` (dark mode + an `brand` emerald color scale, currently unused but kept for parity with the source template). **Lucide** icons are also loaded via CDN (`unpkg.com/lucide@latest`) and initialized in `wwwroot/js/site.js` on `DOMContentLoaded`. This is fine for now but is not production-grade (no build step, relies on two CDNs at runtime, no SRI/version pinning) — swap for a real Tailwind CLI/PostCSS build before shipping, per the original recommendation.
- **`wwwroot/css/site.css` was fully rewritten.** It no longer holds general component styles (the old `.card`/`.btn-primary`/`.notes-input`/etc. classes are gone) — those are now inline Tailwind utility classes in each view. The file only keeps what Tailwind's CDN runtime JIT can't generate on its own: scrollbar styling, and badge/score classes whose *names* are emitted from C# (`BranchRow.ScoreCssClass`, `AuditReportViewModel.ScoreCssClass` → `score-good`/`score-mid`/`score-bad`; `Tickets.cshtml`'s local `SeverityBadgeClass`/`StatusBadgeClass` `@functions` → `badge-high`/`badge-medium`/`badge-low`, `status-open`/`status-inprogress`/`status-closed`/`status-rejected`). Don't remove these classes from `site.css` even though Tailwind is in play — they're load-bearing.
- **`wwwroot/js/site.js` is new** — Lucide init, a `showToast()` helper (unused today; no controller sets the `data-toast-success`/`data-toast-error` body attributes it looks for), and a `#sidebar-toggle`/`#sidebar` mobile toggle hook that has no corresponding button in the markup yet (add one if a mobile hamburger is wanted later).
- **RTL is preserved** (`<html lang="ar" dir="rtl">`). The sidebar is the first child of the layout's flex row, which browsers place on the visual right under `dir="rtl"` automatically — don't add `flex-row-reverse` or hardcoded `left/right` positioning, and prefer Tailwind's logical-property utilities (`ps-`/`pe-`, `ms-`/`me-`, `border-s`/`border-e`, `start-`/`end-`, `text-start`/`text-end`) over `l/r` ones anywhere new markup is added.
- **No C#, routes, model binding, or anti-forgery tokens were touched** — every `asp-for`/`asp-controller`/`asp-action`/`asp-route-*`, every `Answers[i].*` field name in `CreateAudit.cshtml`, and every `[ValidateAntiForgeryToken]`-backed form still points at the same actions with the same parameter names as before. This was a view/CSS/JS-only pass.
- **Not build-verified**, same caveat as the rest of this doc — this session had neither NuGet access nor shell access on the dev machine, only file read/write. Run `dotnet build` and eyeball each page after pulling these changes; Tailwind's arbitrary-value/logical-property classes used here (`text-[10px]`, `ps-5`, `border-e`, `end-5`, etc.) need Tailwind ≥3.3, which the CDN's `latest` build should satisfy, but this wasn't confirmed against a running app.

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

## Home dashboard: branch table redesign (2026-09-14, later same day)

`QualityManagerController.Dashboard()` / `Views/QualityManager/Dashboard.cshtml` (the "Home" page, see the earlier "Home" rename note above) — the branch table was restyled to match a reference screenshot ("Branch Network Health & Quality Index": Branch Name / Area Region / Branch Manager / Audit Score / Health Score bar / Open Issues / POS Availability). Per the user's explicit choices, two of that reference's columns don't correspond to anything BranchAudit tracks, so:

- **Health Score bar**: no separate "health" metric exists in the domain, so per the user's choice it reuses the same `LastScore` value as the % badge, just rendered a second time as a progress bar (`BranchRow.LastScore` → `Math.Clamp((int)Math.Round(...), 0, 100)`, fixed emerald fill regardless of value — no new scoring logic was invented).
- **POS Availability**: dropped entirely, per the user's choice — there's no POS/sync integration in this app, so no fabricated "Synced" pill was added.
- **Area Region** and **Branch Manager** *are* backed by real data and were added: `BranchRow.AreaRegion` = `Branch.City`; `BranchRow.BranchManagerName` = the `FullName` of whichever `BranchManager`-role `ApplicationUser` has `ManagedBranchId` pointing at that branch (looked up once via `_userManager.GetUsersInRoleAsync(nameof(UserRole.BranchManager))` into a dictionary, not per-row, to avoid N+1 queries). `BranchRow.LastVisitDate` was removed (unused now — the reference design doesn't have a last-visit column and nothing else read that property).
- Table now has 6 columns instead of the previous 4; column headers and colspans in `Dashboard.cshtml` were updated to match. The KPI card row above the table was left as-is (already matches the dark-card aesthetic).
- **Not build-verified**, same caveat as the rest of this doc.

## Layout: full-width main content + "Core Operational Workflow Cycle" (2026-09-14, later same day)

Follow-up after the user compared the running app against the original source template (`index.html`, the "KABO SOP" demo the whole theme was adapted from back in the first "UI theme" pass — see above) and asked for two layout fixes plus one missing component:

- **`Views/Shared/_Layout.cshtml`**: the `<main>` content wrapper was `<div class="max-w-6xl mx-auto space-y-6">`, capping every page's content at 1152px and centering it — on any screen wider than that, this left large empty margins on both sides, which is what was reported as "massive empty dark spaces." Changed to `<div class="w-full space-y-6">` so content stretches to fill `<main>` (which is itself `flex-1`, i.e. all remaining width next to the sidebar). This is a **shared-layout change, so it affects every page**, not just the Home dashboard — this was intentional (the ask was generic, "main container, cards, and data table"), and it's safe because every other page's own content already self-constrains where it needs to (e.g. `Login.cshtml`/`SelectBranch.cshtml` cards use their own `max-w-md`/`max-w-lg`; `Branches.cshtml`/`Supervisors.cshtml`/`Dashboard.cshtml` tables already use `w-full` internally and will now genuinely fill the wider space instead of being capped).
- **Sidebar**: audited but **not changed** — `<aside id="sidebar">` in `_Layout.cshtml` is already unconditionally full-height (parent chain is `body.h-full.flex.flex-col` → `header.shrink-0` → `div.flex.flex-1.overflow-hidden` → `aside.shrink-0` + `main.flex-1`), and only hidden when `User.Identity.IsAuthenticated` is false. If it still doesn't appear in the browser after this pass: check whether the page was viewed logged out, and remember `dir="rtl"` places it on the **visual right**, not the left like the LTR reference template — that's an intentional carryover from the original UI theme pass, not a bug. Confirm on a real render before assuming it's still broken.
- **New "دورة سير العمل التشغيلية" (Core Operational Workflow Cycle) component**, added to `Dashboard.cshtml` between the KPI card row and the branch table: 6 small cards (رصد/تحليل/تعيين/تنفيذ/تحقق/تعلّم — Detect/Analyze/Assign/Act/Verify/Learn), the 6th highlighted in emerald. This is static/informational (no view-model changes), but its subtitles were deliberately written to describe **BranchAudit's actual pipeline**, not copied from the unrelated demo template: e.g. step 6 ("تعلّم — تصعيد الخطورة يمنع التكرار") refers to the real severity-escalation logic in `SubmitAuditCommandHandler.CalculateSeverity` (1st occurrence → Low, 2nd → Medium, 3rd+ → High). The reference template's other decorative elements — "Foodics POS Synced," "Critical Unresolved Issues," "Recurring AI Pattern Violations," an "AI Operations Intelligence" nav item — were deliberately **not** added; none of them correspond to anything this app tracks, and the user had already asked (in the branch-table redesign, above) to drop fabricated metrics like POS status rather than invent fake data for them.
- **Not build-verified**, same caveat as the rest of this doc.

## Home dashboard: clickable Open Issues + last-visit report column (2026-09-14, later same day)

Follow-up on the branch-table redesign above, after the user pointed at the "المشاكل المفتوحة" (Open Issues) column on the now-working live table and asked for it to link through to that branch's current tickets, plus a new column to view the last visit's full report including question-level answers.

- **`BranchRow`** (`QualityManagerViewModels.cs`) gained `BranchId` and `LastAuditId` (nullable `int`, id of the branch's most recent submitted `Audit`). `QualityManagerController.Dashboard()` now populates both when building each row — `LastAuditId` comes from the same "most recent audit per branch" query the dashboard already ran for `LastScore`, just also keeping the audit's `Id`.
- **New action `BranchTickets(int branchId)`** on `QualityManagerController` — loads the branch's **open** tickets (`Status` not `Closed`/`Rejected`), newest first, into a new `BranchTicketsViewModel` (`BranchId`, `BranchName`, `List<TicketRow>` — reuses the existing `TicketRow` from `BranchManagerViewModels.cs` rather than duplicating it). New view `Views/QualityManager/BranchTickets.cshtml`, styled like `BranchManager/Tickets.cshtml` (same severity/status badge classes) but **read-only** — no close-ticket action, since resolving tickets is still exclusively `BranchManagerController.CloseTicket`'s job; this is a cross-branch review screen for the Quality Manager, not a second way to close tickets.
- **New action `AuditReport(int auditId)`** on `QualityManagerController` — a QualityManager-facing sibling of `SupervisorController.AuditReport`, **without** that action's `Forbid()` ownership check (a Quality Manager legitimately reviews any branch's any audit, not just their own). Loads the audit with its category scores *and*, new, every individual `AuditAnswer` (question text, Yes/No, notes, attached photo URLs), grouped by category in the view. New view models `QualityManagerAuditReportViewModel` and `AuditAnswerDetailRow`; new view `Views/QualityManager/AuditReport.cshtml`, extending the existing category-score table layout (reused from `Supervisor/AuditReport.cshtml`'s structure) with a new "إجابات الأسئلة" (question answers) section — each answer shows its Yes/No badge, optional notes, and photo thumbnails linking to the full-size image.
- **`Dashboard.cshtml`**: the "المشاكل المفتوحة" cell is now a link (`asp-action="BranchTickets" asp-route-branchId="@row.BranchId"`), same red/gray coloring as before, just clickable now. A new 7th column "آخر تقرير" (Last Report) was added, linking to `AuditReport` via `asp-route-auditId="@row.LastAuditId"` when the branch has at least one submitted audit, else showing a muted "-" like the other optional columns. Table header and the empty-state `colspan` were updated from 6 to 7 columns accordingly.
- Both new routes use default conventional routing (no explicit `[HttpGet("...")]` attribute route was added, unlike `SupervisorController.AuditReport`'s special-cased path) — links are built with `asp-route-*` tag helpers, producing `?branchId=` / `?auditId=` query strings, consistent with most other links already in this controller.
- **Not build-verified**, same caveat as the rest of this doc.

## Known issue: local dev DB schema does not match the current EF model

Discovered 2026-09-14 while testing `/Supervisor/CreateAudit`: `SqlNullValueException` reading `AuditQuestion.Weight` (a column that exists but had `NULL` in at least one row), then separately `SqlException: Invalid column name 'UploadedAt'` on `AuditAnswerAttachments` (a column EF's model declares — `AuditAnswerAttachment.UploadedAt` — that the physical table doesn't have at all). Both point at the same root cause already flagged elsewhere in this doc: **no `Migrations` folder exists, so the dev database was created/altered by some means other than a clean EF migration from the current model, and has drifted from it.** Treat any "Invalid column name" or unexpected `SqlNullValueException` as this same class of bug, not a new code bug, until the schema has been regenerated from a real `Add-Migration`/`Update-Database` pass (see the entries above and in "Things to double check" for detail). Expect more of these to surface as untested areas of the app get exercised.

## Resource-oriented controllers (2026-09-15)

Requested as: eliminate the duplication caused by organizing controllers around *roles*
(`BranchManagerController`, `SupervisorController`, `QualityManagerController` each
re-implementing near-identical ticket/report code, each hardcoding its own single-role
`[Authorize(Roles = "...")]`) and replace them with controllers organized around
*resources* instead, with two concerns kept explicitly separate:

- **Authorization** — *what actions* a signed-in user may perform. Expressed as named
  policies in `Authorization/Policies.cs` (`ViewTickets`, `CloseTickets`, `SubmitVisits`,
  `ViewAnyVisit`, `ManageBranches`, `ManageSupervisors`, `ManageTemplates`,
  `ViewDashboard`), each mapped to one or more roles via `AddAuthorization(...)` in
  `Program.cs`. Controllers/actions declare `[Authorize(Policy = Policies.X)]` instead of
  repeating role lists, so "who can do what" lives in one place instead of being
  re-decided per role-controller.
- **Data Scope** — *which branch data* a user can see. Centralized in
  `Services/IBranchAccessService`/`BranchAccessService` (`Services/`), which replaces the
  ad hoc scoping every role controller used to invent on its own
  (`BranchManagerController.GetManagedBranchIdAsync`, `SupervisorController`'s inline
  `SupervisorBranches` query, `QualityManagerController` simply never filtering).
  `GetAccessibleBranchIdsAsync()` returns `null` for unrestricted access (QualityManager)
  or the caller's actual branch set otherwise (BranchManager: their one
  `ManagedBranchId`; Supervisor: every branch linked via `SupervisorBranch`).
  `CanAccessBranchAsync(branchId)` is the per-request convenience check. This does **not**
  cover ownership-style checks that aren't about branch membership — e.g. "a Supervisor
  may only view their own submitted visit reports" (`VisitsController.Report`) stays an
  explicit `audit.SupervisorId != currentUserId` check, since two different supervisors
  can legitimately be assigned to the same branch; that's a different scope axis than
  "which branches," so it wasn't forced through `IBranchAccessService`.

**New controllers** (`Controllers/`), each `[Authorize(Policy = ...)]`-gated per action
where a single controller serves more than one role:

| Controller | Replaces | Actions |
|---|---|---|
| `TicketsController` | `BranchManagerController` (ticket actions) + `QualityManagerController` (ticket actions) | `Index`, `Branch(branchId)`, `Details(ticketId)`, `Close(ticketId)` [`CloseTickets` policy only] |
| `VisitsController` | `SupervisorController` (visit actions) + `QualityManagerController.AuditReport` | `SelectBranch`, `Create` (GET/POST), `History`, `Report(auditId)` [own visits only], `Details(auditId)` [`ViewAnyVisit` policy] |
| `BranchesController` | `QualityManagerController.Branches`/`CreateBranch` | `Index`, `Create` |
| `SupervisorsController` | `QualityManagerController`'s Supervisors admin actions | `Index`, `Create`, `EditBranches(supervisorId)`, `UpdateBranches(supervisorId)`, `ToggleActive(supervisorId)` |
| `QuestionsController` | `QualityManagerController.Questions`/`CreateTicketType`/`CreateCategory`/`CreateQuestion` | `Index(templateId)`, `CreateTicketType`, `CreateCategory`, `CreateQuestion` |
| `TemplatesController` | `QualityManagerController.CreateTemplate` | `Create` (no `Index` of its own — the template picker lives on `QuestionsController.Index`, which is where a template's content is actually edited) |
| `DashboardController` | `QualityManagerController.Dashboard`/`Admin` | `Index`, `Admin` — kept as its own small controller since it only aggregates counts/rows from the other resources, it isn't a CRUD resource itself |

`AuditsController` (the `/api/audits` JSON endpoint) and `HomeController` were left
untouched — neither was part of the role-controller duplication this refactor targets.

**View models** were split the same way, one file per resource in `Models/`:
`TicketsViewModels.cs`, `VisitsViewModels.cs` (note: `QualityManagerAuditReportViewModel`
was renamed `VisitDetailsViewModel` to match `VisitsController.Details`),
`DashboardViewModels.cs`, `BranchesViewModels.cs`, `SupervisorsViewModels.cs`,
`QuestionsViewModels.cs`. Two view models that used to be genuinely duplicated
class-for-class between the two role controllers (`TicketRow`/`TicketDetailsViewModel`
in particular) now exist exactly once.

**Views** moved to match: `Views/Tickets/{Index,Details,Branch}.cshtml`,
`Views/Visits/{SelectBranch,Create,History,Report,Details}.cshtml`,
`Views/Branches/Index.cshtml`, `Views/Supervisors/{Index,EditBranches}.cshtml`,
`Views/Questions/Index.cshtml`, `Views/Dashboard/{Index,Admin}.cshtml`. The two ticket
views that were near-identical copies (`BranchManager/Tickets.cshtml` vs
`QualityManager/Tickets.cshtml`, and their `TicketDetails.cshtml` counterparts) are now
one view each, with `User.IsInRole(...)` guarding the one real difference (whether the
branch column / close button renders) instead of two nearly-identical `.cshtml` files.
`VisitsController.Report` (Supervisor, own visit) and `.Details` (QualityManager, any
branch) deliberately stayed as **two** views, not merged into one — the two roles are
genuinely shown different levels of detail (Details adds a per-question answers section
Report never had), so collapsing them would have changed what a Supervisor sees, not just
where the code lives.

**Login redirects** (`AccountController.Login`) were repointed: Supervisor →
`Visits/SelectBranch`, BranchManager → `Tickets/Index`, QualityManager →
`Dashboard/Index`. `Views/Shared/_Layout.cshtml`'s sidebar links and the header's Admin
button "active" highlight were updated to the new controller/action names — the Admin
highlight now checks a small set of controllers (`Branches`, `Supervisors`, `Questions`,
`Templates`, plus `Dashboard/Admin`) instead of one controller's action list, since the
admin hub now spans multiple controllers.

**`Program.cs`** gained `AddHttpContextAccessor()` (defensive — `BranchAccessService`
needs it; harmless if `AddInfrastructure` already registers it) and
`AddScoped<IBranchAccessService, BranchAccessService>()`, plus the `AddAuthorization(...)`
policy block described above.

**The three old role controllers and their view models were emptied, not deleted** —
`BranchManagerController.cs`, `SupervisorController.cs`, `QualityManagerController.cs`,
`Models/BranchManagerViewModels.cs`, `Models/QualityManagerViewModels.cs`,
`Models/SupervisorViewModels.cs` now contain only a namespace declaration and a comment
pointing at their replacement. This was necessary, not optional: their old types
(`TicketRow`, `TicketsViewModel`, etc.) have the same names as the new resource-based view
models, so leaving the old classes in place would be a straight `CS0101` duplicate-type
compile error. The session that did this refactor had no shell access on the dev
machine (`mcp__remote-devices__device_bash` wasn't available), only file read/write
through the device bridge — it could overwrite file *contents* but not delete or rename
files. **Please delete, from the repo:**

- `src/BranchAudit.WebApi/Controllers/BranchManagerController.cs`
- `src/BranchAudit.WebApi/Controllers/SupervisorController.cs`
- `src/BranchAudit.WebApi/Controllers/QualityManagerController.cs`
- `src/BranchAudit.WebApi/Models/BranchManagerViewModels.cs`
- `src/BranchAudit.WebApi/Models/QualityManagerViewModels.cs`
- `src/BranchAudit.WebApi/Models/SupervisorViewModels.cs`
- `src/BranchAudit.WebApi/Views/BranchManager/` (whole folder — orphaned, nothing routes here anymore)
- `src/BranchAudit.WebApi/Views/QualityManager/` (whole folder — orphaned)
- `src/BranchAudit.WebApi/Views/Supervisor/` (whole folder — orphaned)

None of those deletions are required for the app to *compile* (the emptied .cs files
declare no types, and orphaned .cshtml files under a since-abandoned route just never get
hit), but they're real dead code and will confuse the next person navigating the repo
(same situation this doc already flagged once before, for the old Razor Pages `Pages/`
folder — see "WebApi layer notes" above).

**Note (2026-09-15, later same day):** as of the "Admin: Employees + branch-manager
assignment" work below, the Controllers folder listing no longer shows
`BranchManagerController.cs`/`SupervisorController.cs`/`QualityManagerController.cs` at
all — they appear to have been deleted since this section was written. The three emptied
`Models/*ViewModels.cs` placeholder files and the three orphaned `Views/{BranchManager,
QualityManager,Supervisor}/` folders were **not** confirmed either way in that same pass
(they weren't part of that session's file list) — check whether they're still sitting
there before assuming this cleanup is fully done.

**Not build-verified**, same standing caveat as every other entry in this doc — this
session had neither NuGet registry access nor shell access on the dev machine, only file
read/write through the remote-device bridge. This refactor touched routing, DI
registration and every menu link in the app; before trusting it:

1. Delete the nine paths listed above (see the 2026-09-15 note just above — some may
   already be gone).
2. `dotnet build` — the highest-risk spots for a compile error are `Program.cs` (new
   `using`s, the `AddAuthorization` block referencing `Policies`/`UserRole`) and any
   `asp-controller`/`asp-action` reference this pass might have missed (grep the repo for
   `"BranchManager"`, `"QualityManager"`, `"Supervisor"` as `asp-controller` values —
   there should be none left outside the emptied/orphaned files above).
3. Log in as each of the three seeded/created roles and smoke-test every sidebar link:
   Supervisor (بدء زيارة → SelectBranch/Create, زياراتي السابقة → History/Report),
   BranchManager (التذاكر → Tickets/Index, تفاصيل → Details, قفل → Close), QualityManager
   (Home → Dashboard/Index including the "آخر تقرير"/"المشاكل المفتوحة" links now pointing
   at `Visits/Details` and `Tickets/Branch`, Admin → the admin cards → Branches/
   Employees/Supervisors/Questions, and template creation from `Questions/Index`).
4. Confirm a BranchManager still can't reach `Tickets/Close` for a ticket outside their
   branch, and a Supervisor still gets `Forbid()` on `Visits/Report` for another
   supervisor's audit — both checks moved but should behave identically to before.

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

## Home dashboard: clickable stat boxes + branch cards view (2026-09-15, later same day)

**Request:** the four stat boxes at the top of the Home dashboard (`الفروع`, `متوسط السكور`, `التذاكر المفتوحة`, `تذاكر عالية الخطورة`) weren't links. Asked to make them clickable, with the "الفروع" box in particular opening a view that shows each branch as a box/card: branch name, branch manager name, branch manager email, last score, and any open tickets.

**What was built**, all under `src/BranchAudit.WebApi/`:

- **`DashboardController`** — the branch-row-building logic that `Index()` already had (loop over active branches, look up the `BranchManager`-role user via `ManagedBranchId`, most recent submitted `Audit` for score/date, open ticket count) was pulled into a private `BuildBranchRowsAsync()` so it has exactly one implementation. `Index()` now just calls it. New `BranchesOverview()` action calls the same method and returns the rows as `BranchesOverviewViewModel` for the new card view.
- **`Models/DashboardViewModels.cs`** — `BranchRow` gained `BranchManagerEmail` (from `ApplicationUser.Email`, the same manager lookup `BranchManagerName` already used — `IdentityUser.Email` needed no new query). New `BranchesOverviewViewModel { List<BranchRow> Branches }`.
- **`Views/Dashboard/Index.cshtml`** — all four stat boxes are now `<a>` tags instead of `<div>`s (hover border + arrow-left icon for affordance): "إجمالي الفروع" and "متوسط السكور" link to `Dashboard/BranchesOverview`; "التذاكر المفتوحة" and "تذاكر عالية الخطورة" link to `Tickets/Index`. The existing per-row "open tickets" link in the branch table (→ `Tickets/Branch`) was untouched.
- **New `Views/Dashboard/BranchesOverview.cshtml`** — one card per active branch: name (+ area/city), a score badge, a manager sub-card with name + email (`dir="ltr"` on the email so it doesn't get mirrored by the RTL layout), and a footer row with the open-tickets link (→ `Tickets/Branch`, red when count > 0) and, if the branch has a submitted audit, a "عرض التقرير" link (→ `Visits/Details`). Same card/badge classes (`score-badge`, `.score-good/-mid/-bad`) as the rest of the app, no new CSS.

**Not done:** "التذاكر المفتوحة" and "تذاكر عالية الخطورة" both link to the same unfiltered `Tickets/Index` (it has no status/severity query-string filter today) rather than a severity- or open-only-filtered list — flag if the high-severity box should land somewhere more specific once `TicketsController.Index` supports filtering.

**Caveats:** built over the remote-device file bridge (no `dotnet build`/shell access), same standing limitation as every other change in this file. **Not build-verified.** Before relying on this: run `dotnet build`, then as the seeded Quality Manager click all four Home stat boxes (two should land on the new branch-cards view, two on the tickets list) and confirm a branch with an assigned manager shows that manager's real email on its card.

## Tickets: "Assigned To" column/field (2026-09-15, later same day)

**Request:** show who a ticket is assigned to, in the ticket views.

**Design basis:** there's no `AssignedToUserId` (or similar) column on `Ticket` — per the ticket-workflow policy defined this same day (project doc `ticket-workflow-assignment-resolution-closure-rules.md`, not yet built), every ticket source's Handler is the branch's Branch Manager. So "assigned to" is derived, the same way `DashboardController`/`BranchesController` already derive `BranchManagerName`: the `BranchManager`-role user whose `ApplicationUser.ManagedBranchId` equals the ticket's `BranchId`. No schema change.

**What was built**, all under `src/BranchAudit.WebApi/`:

- **`TicketsController`** — new private `GetManagerByBranchIdAsync()` (same lookup pattern as `DashboardController.BuildBranchRowsAsync`, factored out here too since three actions now need it) returns `Dictionary<int, ApplicationUser>` keyed by `ManagedBranchId`. `Index()`, `Branch()`, and `Details()`/`BuildTicketDetailsViewModelAsync` all use it to populate the new fields below.
- **`Models/TicketsViewModels.cs`** — `TicketRow` gained `BranchId` (server-side only, not rendered — needed to look up the manager per row) and `AssignedToName`. `TicketDetailsViewModel` gained `AssignedToName` and `AssignedToEmail`.
- **Views** — `Tickets/Index.cshtml` and `Tickets/Branch.cshtml` both got a new "المسؤول" column between الوصف and تاريخ الفتح (colspan on the "no tickets" empty-state row bumped by 1 accordingly in `Index.cshtml`: now `9/8/8/7` depending on `showBranchColumn`/`canClose`, was `8/7/7/6`). `Tickets/Details.cshtml` got a new "المسؤول عن الحل" field next to "تاريخ الفتح", showing the manager's name and email (email `dir="ltr"` so RTL doesn't mirror it), or "غير محدد" when the branch has no manager assigned yet.

**Caveats:** built over the remote-device file bridge (no `dotnet build`/shell access), same standing limitation as every other change in this file. **Not build-verified.** Before relying on this: run `dotnet build`, then confirm a ticket on a branch with an assigned manager shows that manager's name (and email, on Details) in all three views, and a ticket on a branch with no manager shows "غير محدد" instead of an exception.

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

## Admin area: sidebar navigation (2026-09-15, later same day)

**Request:** a sidebar for the admin area so its pages (الفروع، الموظفون، المشرفون، الأسئلة والقوالب) can be navigated between directly, instead of only reachable by going back to the Admin hub (`Dashboard/Admin`) and clicking a card each time.

**What was built** — `Views/Shared/_Layout.cshtml` only:

- New helper `IsController(params string[] controllers)` alongside the existing `IsActive(controller, actions)` — checks the controller only, ignoring the action, so an admin nav link stays highlighted across every action of its controller (e.g. `Branches/Edit/5` still highlights "الفروع", not just `Branches/Index`). `IsAdminArea()` (used by the header's existing "Admin" button highlight) was refactored to reuse it instead of its own inline array-check — same behavior, less duplication.
- The QualityManager block in `<aside id="sidebar">` gained a labeled "لوحة الإدارة" group (small uppercase label + top border, visually separated from the existing Home/التذاكر links above it) with five links, always visible for QualityManager (not conditional on already being in the admin area — the point is to jump *into* any admin page directly, not just move between them once already there):
  - الرئيسية → `Dashboard/Admin` (the hub itself)
  - الفروع → `Branches/Index`, active via `IsController("Branches")`
  - الموظفون → `Employees/Index`, active via `IsController("Employees")`
  - المشرفون → `Supervisors/Index`, active via `IsController("Supervisors")`
  - الأسئلة والقوالب → `Questions/Index`, active via `IsController("Questions", "Templates")` (covers `TemplatesController.Create`, which redirects back into `Questions/Index` and has no view of its own)
- Icons match the ones already used for the same destinations on `Dashboard/Admin.cshtml`'s cards (`settings`/`store`/`user-cog`/`users`/`list-checks`), so the sidebar and the hub page read as the same taxonomy.
- No controller/routing changes — this is a `_Layout.cshtml`-only change, same "shared-layout, safe because every page already self-contains its own width/structure" reasoning as the earlier "Layout: full-width main content" pass above.

**Caveats:** built over the remote-device file bridge (`device_stage_files`/`device_commit_files`, no `device_bash`/shell access this session). **Not build-verified.** Before relying on this: run `dotnet build`, then as QualityManager confirm all five new sidebar links land on the right page, each one stays highlighted while navigating within its own controller (e.g. into `Branches/Edit`), and that the Supervisor/BranchManager sidebars (untouched by this change) still render exactly as before.

## Things to double check before relying on this doc

- **Build not yet verified** — see "WebApi layer notes", "Resource-oriented controllers" and "Admin: Employees + branch-manager assignment" above. Run `dotnet build` after confirming the `Pages` folder and the nine paths listed in "Resource-oriented controllers" are gone; fix anything that doesn't compile before trusting any of these passes are complete.
- No `Migrations` folder was found — confirm whether migrations exist elsewhere or still need to be generated.
- No test projects exist anywhere in the solution as of this review.
- The dashboard/report views (`Dashboard/Index`, `Visits/Report`, etc.) carry over the original Razor Pages markup essentially unchanged (just re-pointed at controllers/actions across two refactors now) — worth a visual smoke-test after the build is confirmed working.
- `QuestionsController`/`TemplatesController` still build templates/categories/questions through separate simple actions rather than dedicated MediatR commands — inconsistent with the CQRS pattern used for audit submission; flag if this should be refactored to match. `SupervisorsController`/`EmployeesController`/`BranchesController` follow the same simple-action style for consistency, not the MediatR pattern.
- The Supervisors admin screen still has no server-side check preventing a QualityManager from unassigning every branch from a supervisor who has open audits/history there — that's allowed by design (assignment only gates *starting new* visits, via `VisitsController.SelectBranch`/`SubmitAuditCommandHandler`), but flag if product wants a warning before removing a branch with in-progress work.
- The `Policies` in `Authorization/Policies.cs` are all currently 1:1 or simple unions of roles (e.g. `ViewTickets` = BranchManager OR QualityManager) — there's no per-user/per-resource permission override anywhere. If a future request needs finer-grained authorization (e.g. "this specific BranchManager may also view another branch"), that's a bigger change than adding a policy; flag it rather than trying to force it into the current role-based policy scheme.
- There is no server-side check preventing a QualityManager from deactivating their own only-remaining QualityManager account via `EmployeesController.ToggleActive`, or from creating a second `Supervisor`/`BranchManager` account with an email that's already a `Supervisor`/`BranchManager` elsewhere in a different role (Identity's own duplicate-email check on `CreateAsync` still applies — you can't reuse an email at all — but nothing stops one physical person needing two logins if they end up needing two roles). Neither was in scope for this pass; flag if it comes up.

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

## Branch Manager home dashboard + manual ticket creation (2026-09-15, later same day)

**Request:** the user shared a mockup of a per-branch KPI dashboard (health score, last-audit score, open/critical ticket counts, a performance trend line, an issues-by-category donut, a recent-tickets table, and quick actions) and asked for an opinion on making the Branch Manager's page look like it. After discussion, agreed scope: build what's computable from data that already exists, drop/omit anything that would need a fake placeholder (no due-date field exists anywhere, so "overdue tasks" and a "deadline" column were dropped rather than faked), and build the one quick action that turned out not to need new schema at all (manual ticket creation — `Ticket.CreatedManually` already existed but nothing had ever set it to `true`).

**What was built**, all under `src/BranchAudit.WebApi/` (plus a `CreateTickets` policy), over the remote-device file bridge (no `device_bash`/shell access this session either):

- **`DashboardController`** — authorization moved from a class-level `[Authorize(Policy = Policies.ViewDashboard)]` (QualityManager-only) to per-action attributes, since the new action below needs a different, broader policy. New `BranchHome()` action (`[Authorize(Policy = Policies.ViewTickets)]` — BranchManager or QualityManager, matching every other ticket-scoped action) resolves the caller's own branch via `ApplicationUser.ManagedBranchId`, and if none is set, returns a `HasBranch = false` view model instead of every KPI silently reading zero (which would look like a healthy branch rather than a misconfigured account).
  - **"صحة الفرع" (branch health)** = average `TotalScore` across the branch's last 10 submitted `Audit`s — a smoothed figure, deliberately distinct from **"آخر تدقيق"** (just the most recent audit's own score, same value `BranchRow.LastScore` already used elsewhere). The view also shows how many audits went into the average (`AuditsConsideredForHealth`) so "82%" isn't read as more statistically solid than it is on a branch with only one or two visits so far.
  - **"قضايا مفتوحة" / "قضايا عالية الخطورة"** reuse the exact same open-ticket / high-severity-open-ticket counting logic already used by `DashboardController.Index`/`BuildBranchRowsAsync`, just scoped to one branch instead of summed across all of them.
  - **Performance trend** = the same last-10-audits query, ordered oldest-first, rendered as a Chart.js line only when there are ≥ 2 points (a single audit isn't a trend — the view shows an "insufficient data" message instead of a 1-point chart).
  - **Category donut** = currently-open (not `Closed`/`Rejected`) tickets for the branch grouped by `TicketType.Name`, rendered as a Chart.js doughnut with a direct-label legend (not color alone) using the `dataviz` skill's validated 8-slot dark-mode categorical palette (`#3987e5, #d95926, #199e70, #c98500, #d55181, #008300, #9085e9, #e66767`, re-validated with `scripts/validate_palette.js` against this app's actual `#0f172a` card surface — all 8 checks pass). Folds anything past 8 categories into "أخرى" server-side rather than silently dropping them.
  - **"أحدث التذاكر"** = the branch's 5 most recent tickets, any status, reusing the existing `TicketRow` model and the same severity/status badge classes as every other ticket table (including the `Resolved`/`Reopened` cases added earlier the same day).
  - **Deliberately dropped from the mockup**: an "overdue tasks" stat tile and a "deadline"/"priority" pair of table columns — `Ticket` has no due-date field anywhere in the model, and faking one would just be a placeholder number. Also dropped: an "إكمال قائمة فحص" (run a checklist) quick action — that's the Supervisor-only audit flow today, and turning it into a BranchManager action too is a role/permission decision the user explicitly did not opt into this pass.
- **New `Policies.CreateTickets`** (BranchManager only) + matching `Program.cs` registration.
- **`TicketsController.Create`** (GET renders the form, POST creates it) — resolves the caller's own branch the same way `BranchHome` does (no branch picker needed, a BranchManager only ever has one), validates the picked `TicketType` is real/active and the description isn't blank, then creates a `Ticket` with `CreatedManually = true`, `Status = Open`, and writes the matching `TicketStatusLog` row in the same `SaveChangesAsync` call (via the `TicketStatusLog.Ticket` navigation property instead of a separately-saved `TicketId`, so EF Core fixes up the new ticket's id automatically). Answers half of the open question from the original ticket-workflow doc ("who can create a Manually-Reported ticket") — BranchManager, for their own branch; whether a Supervisor should also get an entry point is still open.
- **New view `Views/Tickets/Create.cshtml`** — ticket-type dropdown (active `TicketType`s only), severity dropdown, description textarea, styled like the app's other forms.
- **`Views/Shared/_Layout.cshtml`** — BranchManager's sidebar gained a "الرئيسية" link to `Dashboard/BranchHome` above the existing "التذاكر" link (same Home-then-Tickets order QualityManager's sidebar already uses); "التذاكر"'s active-state check extended to include the new `Create` action.
- **`AccountController.Login`** — BranchManager's post-login redirect changed from `Tickets/Index` to `Dashboard/BranchHome`; `Tickets/Index` is still reachable from the sidebar for the full list.
- **Chart.js** (`chart.js@4.4.4`, jsDelivr CDN) is now loaded, but only on `Dashboard/BranchHome` when there's actually a chart to draw — no other page's load time is affected. This is the app's first chart of any kind; every other "chart-shaped" thing in the UI so far (the audit-score progress bar on `Dashboard/Index`) is a plain Tailwind div, not a charting library.

**Deliberately not done** (see the "Deliberately dropped" bullet above, and the AskUserQuestion answer that scoped this): due dates/priority on tickets, and letting BranchManager run checklists — both would need real product decisions, not just this page.

**Caveats: not build-verified** (no `dotnet build`/shell access from this session). Before relying on this:
1. `dotnet build` — check `DashboardController`'s per-action `[Authorize]` split compiles cleanly (the class no longer has one), and that `Json`/`System.Text.Json` usage in `BranchHome.cshtml` doesn't collide with anything.
2. Log in as a seeded BranchManager: confirm landing on `Dashboard/BranchHome` instead of the ticket list, that the KPI tiles show real numbers (not all zero/dash unless the branch genuinely has no audits/tickets yet), that the performance line only appears with ≥ 2 audits, and that the category donut's legend colors match the wedge colors 1:1.
3. Click "إنشاء قضية جديدة", submit with no description (should error inline, not lose the form), then submit a real one — confirm it lands on `Tickets/Details` showing `CreatedManually` as "(يدويًا)" and an `Open` row in the status log.
4. Confirm a BranchManager with no `ManagedBranchId` set sees the "no branch assigned" empty state on `Dashboard/BranchHome` instead of a crash or a dashboard full of zeros.
5. Confirm a QualityManager (who also passes the `ViewTickets` policy `BranchHome` uses) doesn't get linked to `Dashboard/BranchHome` from anywhere in their own UI — this page has no `HasBranch = true` path for them since they have no `ManagedBranchId`, so it'd just show the empty state if they navigated there directly, which is fine but untested.
