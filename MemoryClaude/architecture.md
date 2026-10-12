# BranchAudit — Architecture, domain model, business rules, layer conventions, resource-oriented controllers

> Moved verbatim from the root CLAUDE.md on 2026-09-26 (original: MemoryClaude/CLAUDE.backup.md). Sections keep their original order and dates; later dated sections in other MemoryClaude files may supersede them — see the index in CLAUDE.md.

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
