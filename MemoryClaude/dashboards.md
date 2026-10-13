# BranchAudit — Dashboards (Home, BranchHome, SupervisorHome, BranchesOverview)

> Moved verbatim from the root CLAUDE.md on 2026-09-26 (original: MemoryClaude/CLAUDE.backup.md). Sections keep their original order and dates; later dated sections in other MemoryClaude files may supersede them — see the index in CLAUDE.md.

## Home dashboard: branch table redesign (2026-09-14, later same day)

`QualityManagerController.Dashboard()` / `Views/QualityManager/Dashboard.cshtml` (the "Home" page, see the earlier "Home" rename note above) — the branch table was restyled to match a reference screenshot ("Branch Network Health & Quality Index": Branch Name / Area Region / Branch Manager / Audit Score / Health Score bar / Open Issues / POS Availability). Per the user's explicit choices, two of that reference's columns don't correspond to anything BranchAudit tracks, so:

- **Health Score bar**: no separate "health" metric exists in the domain, so per the user's choice it reuses the same `LastScore` value as the % badge, just rendered a second time as a progress bar (`BranchRow.LastScore` → `Math.Clamp((int)Math.Round(...), 0, 100)`, fixed emerald fill regardless of value — no new scoring logic was invented).
- **POS Availability**: dropped entirely, per the user's choice — there's no POS/sync integration in this app, so no fabricated "Synced" pill was added.
- **Area Region** and **Branch Manager** *are* backed by real data and were added: `BranchRow.AreaRegion` = `Branch.City`; `BranchRow.BranchManagerName` = the `FullName` of whichever `BranchManager`-role `ApplicationUser` has `ManagedBranchId` pointing at that branch (looked up once via `_userManager.GetUsersInRoleAsync(nameof(UserRole.BranchManager))` into a dictionary, not per-row, to avoid N+1 queries). `BranchRow.LastVisitDate` was removed (unused now — the reference design doesn't have a last-visit column and nothing else read that property).
- Table now has 6 columns instead of the previous 4; column headers and colspans in `Dashboard.cshtml` were updated to match. The KPI card row above the table was left as-is (already matches the dark-card aesthetic).
- **Not build-verified**, same caveat as the rest of this doc.

## Home dashboard: clickable Open Issues + last-visit report column (2026-09-14, later same day)

Follow-up on the branch-table redesign above, after the user pointed at the "المشاكل المفتوحة" (Open Issues) column on the now-working live table and asked for it to link through to that branch's current tickets, plus a new column to view the last visit's full report including question-level answers.

- **`BranchRow`** (`QualityManagerViewModels.cs`) gained `BranchId` and `LastAuditId` (nullable `int`, id of the branch's most recent submitted `Audit`). `QualityManagerController.Dashboard()` now populates both when building each row — `LastAuditId` comes from the same "most recent audit per branch" query the dashboard already ran for `LastScore`, just also keeping the audit's `Id`.
- **New action `BranchTickets(int branchId)`** on `QualityManagerController` — loads the branch's **open** tickets (`Status` not `Closed`/`Rejected`), newest first, into a new `BranchTicketsViewModel` (`BranchId`, `BranchName`, `List<TicketRow>` — reuses the existing `TicketRow` from `BranchManagerViewModels.cs` rather than duplicating it). New view `Views/QualityManager/BranchTickets.cshtml`, styled like `BranchManager/Tickets.cshtml` (same severity/status badge classes) but **read-only** — no close-ticket action, since resolving tickets is still exclusively `BranchManagerController.CloseTicket`'s job; this is a cross-branch review screen for the Quality Manager, not a second way to close tickets.
- **New action `AuditReport(int auditId)`** on `QualityManagerController` — a QualityManager-facing sibling of `SupervisorController.AuditReport`, **without** that action's `Forbid()` ownership check (a Quality Manager legitimately reviews any branch's any audit, not just their own). Loads the audit with its category scores *and*, new, every individual `AuditAnswer` (question text, Yes/No, notes, attached photo URLs), grouped by category in the view. New view models `QualityManagerAuditReportViewModel` and `AuditAnswerDetailRow`; new view `Views/QualityManager/AuditReport.cshtml`, extending the existing category-score table layout (reused from `Supervisor/AuditReport.cshtml`'s structure) with a new "إجابات الأسئلة" (question answers) section — each answer shows its Yes/No badge, optional notes, and photo thumbnails linking to the full-size image.
- **`Dashboard.cshtml`**: the "المشاكل المفتوحة" cell is now a link (`asp-action="BranchTickets" asp-route-branchId="@row.BranchId"`), same red/gray coloring as before, just clickable now. A new 7th column "آخر تقرير" (Last Report) was added, linking to `AuditReport` via `asp-route-auditId="@row.LastAuditId"` when the branch has at least one submitted audit, else showing a muted "-" like the other optional columns. Table header and the empty-state `colspan` were updated from 6 to 7 columns accordingly.
- Both new routes use default conventional routing (no explicit `[HttpGet("...")]` attribute route was added, unlike `SupervisorController.AuditReport`'s special-cased path) — links are built with `asp-route-*` tag helpers, producing `?branchId=` / `?auditId=` query strings, consistent with most other links already in this controller.
- **Not build-verified**, same caveat as the rest of this doc.

## Home dashboard: clickable stat boxes + branch cards view (2026-09-15, later same day)

**Request:** the four stat boxes at the top of the Home dashboard (`الفروع`, `متوسط السكور`, `التذاكر المفتوحة`, `تذاكر عالية الخطورة`) weren't links. Asked to make them clickable, with the "الفروع" box in particular opening a view that shows each branch as a box/card: branch name, branch manager name, branch manager email, last score, and any open tickets.

**What was built**, all under `src/BranchAudit.WebApi/`:

- **`DashboardController`** — the branch-row-building logic that `Index()` already had (loop over active branches, look up the `BranchManager`-role user via `ManagedBranchId`, most recent submitted `Audit` for score/date, open ticket count) was pulled into a private `BuildBranchRowsAsync()` so it has exactly one implementation. `Index()` now just calls it. New `BranchesOverview()` action calls the same method and returns the rows as `BranchesOverviewViewModel` for the new card view.
- **`Models/DashboardViewModels.cs`** — `BranchRow` gained `BranchManagerEmail` (from `ApplicationUser.Email`, the same manager lookup `BranchManagerName` already used — `IdentityUser.Email` needed no new query). New `BranchesOverviewViewModel { List<BranchRow> Branches }`.
- **`Views/Dashboard/Index.cshtml`** — all four stat boxes are now `<a>` tags instead of `<div>`s (hover border + arrow-left icon for affordance): "إجمالي الفروع" and "متوسط السكور" link to `Dashboard/BranchesOverview`; "التذاكر المفتوحة" and "تذاكر عالية الخطورة" link to `Tickets/Index`. The existing per-row "open tickets" link in the branch table (→ `Tickets/Branch`) was untouched.
- **New `Views/Dashboard/BranchesOverview.cshtml`** — one card per active branch: name (+ area/city), a score badge, a manager sub-card with name + email (`dir="ltr"` on the email so it doesn't get mirrored by the RTL layout), and a footer row with the open-tickets link (→ `Tickets/Branch`, red when count > 0) and, if the branch has a submitted audit, a "عرض التقرير" link (→ `Visits/Details`). Same card/badge classes (`score-badge`, `.score-good/-mid/-bad`) as the rest of the app, no new CSS.

**Not done:** "التذاكر المفتوحة" and "تذاكر عالية الخطورة" both link to the same unfiltered `Tickets/Index` (it has no status/severity query-string filter today) rather than a severity- or open-only-filtered list — flag if the high-severity box should land somewhere more specific once `TicketsController.Index` supports filtering.

**Caveats:** built over the remote-device file bridge (no `dotnet build`/shell access), same standing limitation as every other change in this file. **Not build-verified.** Before relying on this: run `dotnet build`, then as the seeded Quality Manager click all four Home stat boxes (two should land on the new branch-cards view, two on the tickets list) and confirm a branch with an assigned manager shows that manager's real email on its card.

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

## Role-specific home dashboards for all 6 real roles (2026-09-16)

**What was requested**: the user shared a 9-panel reference image (a client-branded "KABO AI" F&B dashboard concept — Owner/CEO, GM/Operations Manager, Quality Management, Area Manager, Branch Manager, QC/Inspector, Supervisor, Employee, System Admin) and asked for "our dashboard for each one" to look like it.

**Scope agreed** (via AskUserQuestion before any code changed): BranchAudit only has 6 real roles (`Supervisor`, `BranchManager`, `QualityManager`, `OperationsManager`, `MaintenanceManager`, `CEO` — see `UserRole.cs`) — no Area Manager, QC/Inspector, Employee-login, or System Admin role exists. User picked: build for our 6 real roles only (no new roles added), build directly in the codebase (not a mockup), all roles in one pass. Four of the six roles (`CEO`/`QualityManager`/`OperationsManager`/`MaintenanceManager`) already shared one literal page (`Dashboard/Index`) before this change; `BranchManager` already had its own close match (`Dashboard/BranchHome`, 2026-09-15 — left untouched, it already matches the reference "Branch Manager" panel closely); `Supervisor` had no home dashboard at all (only the audit-taking flow).

**What was built**, all under `src/BranchAudit.WebApi/` and `src/BranchAudit.Domain/`, over the remote-device file bridge (no `dotnet build`/shell access this session):

- **`Dashboard/Index.cshtml` made role-aware** instead of adding 3 more near-duplicate pages/routes/actions for what is otherwise the exact same query (`BuildBranchRowsAsync`). Every one of the 4 roles that land here (`CEO`, `QualityManager`, `OperationsManager`, `MaintenanceManager`) still shares the same KPI row and branch table, but each now gets its own header (icon/title/subtitle) and one role-specific insight panel:
  - **CEO** (read-only — no `ManageX`/`ViewDashboard` policies): "أفضل الفروع أداءً" / "فروع تحتاج متابعة" — top-3/bottom-3 branches by last audit score, computed in the view straight from `Model.Rows` (no new query). Also the only one of the four that does NOT get the "دورة سير العمل التشغيلية" workflow panel — kept for the three admin roles only, dropped for CEO to keep its page read-only/executive in feel.
  - **QualityManager**: a company-wide "توزيع التذاكر المفتوحة حسب الفئة" donut (Chart.js, same categorical palette/pattern as `BranchHome`'s per-branch donut, just without the branch filter).
  - **OperationsManager / MaintenanceManager**: "التذاكر المفتوحة حسب المنطقة" — a horizontal-bar ranking grouped by `Branch.City` (nulls fold into "غير محدد"). There's no separate Area/Region entity in this app, so City is the closest real field to the reference design's "issues by region" panel.
  - New `DashboardViewModel.CategoryBreakdown`/`RegionBreakdown` (both `List<CategoryCount>`, reusing the existing type) computed in `DashboardController.Index()` — same ">8 folds into أخرى" rule as `BranchHomeViewModel.CategoryBreakdown`.
- **New `Dashboard/SupervisorHome` action + view** — Supervisor's first-ever home dashboard. KPI tiles: assigned branches count, visits this month, assigned branches not yet visited today, and a smoothed "متوسط آخر تدقيقاتك" (avg of last ≤10 audits, any branch — same convention as `BranchHome`'s branch-health score). Below that: last-5-visits table (reusing `VisitRow`) and two quick actions (بدء زيارة جديدة → `Visits/SelectBranch`, عرض كل زياراتي → `Visits/History`). New `SupervisorHomeViewModel` in `DashboardViewModels.cs`. Deliberately has nothing like the reference mockup's "مهام مؤجلة" or weather tiles — there's no task/deadline concept in the data model, same reasoning as `BranchHome`'s missing "overdue tasks" tile.
- **New policy `Policies.ViewOwnDashboard`** (Supervisor-only, registered in `Program.cs`) gates `SupervisorHome` — deliberately not reusing `Policies.SubmitVisits` (which is about starting/submitting an audit, not viewing this summary page), to keep following this app's "one named policy per concern" convention.
- **`AccountController.Login`**: Supervisor's post-login redirect changed from `Visits/SelectBranch` to `Dashboard/SupervisorHome` — `Visits/SelectBranch` is still reachable from the sidebar, same pattern as BranchManager's 2026-09-15 redirect change.
- **`Views/Shared/_Layout.cshtml`**: Supervisor's sidebar gained a "الرئيسية" link to `Dashboard/SupervisorHome` above the existing "بدء زيارة" link (same Home-then-action ordering as the BranchManager/QualityManager sidebar blocks).

**Deliberately not done**: no Area Manager / QC-Inspector / Employee-login / System Admin roles added (would be a real product/data-model decision, not a view-layer change — flagged for a future session if wanted); no AI-generated "recommendations" panel (the reference mockup has one on 3 of its 9 panels — no such feature exists here, so it was left out rather than faked); `BranchHome.cshtml` (BranchManager) was reviewed but not changed — it already matches the reference "Branch Manager" panel's KPI/chart/table/quick-actions shape closely from the 2026-09-15 work.

**Caveats: not build-verified** (no `dotnet build`/shell access this session). Before relying on this:
1. `dotnet build` — check the new `Policies.ViewOwnDashboard` constant/registration, the `GroupBy(t => t.Branch.City)` + `g.Key ?? "غير محدد"` EF Core translation in `DashboardController.Index()`, and the anonymous-type projection (`a.Branch.Name` → `.Name`) in `SupervisorHome()` all compile and translate to SQL cleanly.
2. Log in as each of the 6 seeded roles and confirm: CEO/QualityManager/OperationsManager/MaintenanceManager each see a distinct header + insight panel on `Dashboard/Index` (not just the shared KPI row/table); the QualityManager donut's legend colors match its wedges; the Ops/Maintenance region bars are proportional and "غير محدد" only appears if some branch really has no `City` set.
3. Log in as a seeded Supervisor: confirm landing on `Dashboard/SupervisorHome`, that all 4 KPI tiles show real (not placeholder-looking) numbers, "متبقية اليوم" actually decrements after submitting a visit today, and the recent-visits table's "عرض" links land on `Visits/Report/{auditId}` correctly.
4. Confirm a Supervisor with zero assigned branches / zero audits sees sensible empty states (0 tiles, "لسه ما عملتش أي زيارة" row) rather than an exception.

## QualityManager dashboard redesign (2026-09-29)

**Request:** implement `docs/design/qm-dashboard/PROMPT.md` — a new `Dashboard/Index` for **QualityManager only**, matching `qm-dashboard-light.png` / `qm-dashboard-dark.png` (the `.html` mockup is reference only). CEO/Operations/Maintenance must stay exactly as they were. Plan was agreed first; user said OK without choosing, so the two stated defaults were used: `BuildBranchRowsAsync` rewritten set-based (same output), and the overdue rule kept identical to `Ticket.IsOverdue`.

**What was built**
- `DashboardController.Index(string? range, string? city)`: if `User.IsInRole(QualityManager)` → runs the visit lazy top-up (same as SupervisorHome) and returns `View("_QualityManagerDashboard", …)`. Every other role runs the old code unchanged; **`Index.cshtml` was not touched** (the prompt suggested Index choosing a partial; a full view named `_QualityManagerDashboard` does the same without editing the old file, and lets it own a `Scripts` section).
- `Services/QualityDashboardService` (`IQualityDashboardService`, scoped) builds `Models/QualityManagerDashboardViewModel`. Period = last N calendar days up to `AppClock.Today` (today 1 / week 7 / month 30 default / quarter 90 — rolling, not calendar quarter); previous period = the N days before. Audit/visit dates are compared as local dates; ticket/log timestamps (UTC) are shifted by the current Cairo offset.
  - Hero: `Average(TotalScore)` of audits whose `VisitDate` is in the period, vs previous period; 12 × 7-day buckets via `EF.Functions.DateDiffDay(start, VisitDate) / 7`; target = `Dashboard:ComplianceTarget` (appsettings, 85); rating text ≥90/≥85/≥75/else.
  - KPIs: visits `ScheduledDate` in [periodStart, today] → Count / Count(IsCompleted); open tickets now vs **open at the start of the period** (created before it and the latest `TicketStatusLog` before it isn't Closed/Rejected, or no log); overdue = `DueDate < today && Status != Closed` (the `IsOverdue` rule inlined — it's a computed property; note it counts Resolved/Rejected as overdue too) + how many are High; avg resolution = `DateDiffHour(CreatedAt, first Resolved log)` averaged over tickets first resolved in the period (grouped on `TicketStatusLogs` — SQL Server refuses `AVG` over a subquery, that was the first runtime error).
  - Ticket counts/breakdowns are scoped to **active branches** (`ActiveBranchTickets`) so "open tickets" equals the old Home KPI (sum of branch rows). The approval list is not scoped.
  - Notes (rule-based): (1) a question negative in all of a branch's last 3 audits (ties → the question that hits most branches); (2) a department with ≥ `Dashboard:DueSoonDeptThreshold` (3) unresolved tickets due within 48h; (3) biggest positive delta between a branch's last two audits. Each hidden when empty; empty state when none.
  - "Latest N audits per branch" = `BranchRowsQuery.LatestAuditsPerBranch(ctx, n)`: a correlated "fewer than n newer audits (SubmittedAt, Id tiebreak)" count, one SQL query (EF 8 LINQ has no ROW_NUMBER). Used for last audit, last 2, last 3 and the 8-point sparklines.
  - Needs your decision: `Status == Resolved` oldest resolution first, top 5 + total, resolver name from the latest Resolved log; Approve = the same confirm + POST form as Tickets/Details, Reopen = the shared `_RejectTicketModal`. Both actions already redirect via Referer, so they come back to the dashboard (same `?range`) with the existing toast — no controller change. Sent tasks = `SentTasksQuery` (moved verbatim from `TasksController.Sent`), top 4, link to Tasks/Sent. Today's visits = all supervisors, sorted by branch name (Visit has no time field), status only "مكتملة · score" / "مجدولة".
  - Network: branch table from `BranchRowsQuery` + sparkline (inline SVG) + `?city=` segmented filter (table only), bar color relative to target (≥ target−5 / ≥ target−15 / else); open tickets by severity (3 real levels) + by department (no department → "الفرع"); heatmap = each branch's latest audit × `AuditCategoryScore`, columns = union of category names, missing = "—", diverging `color-mix(in oklab, …)` around the target with white text on dark cells; top 5 negative answers (`!IsChecked`, both YesNo and Count) in the period with distinct-branch count.
- `Services/BranchRowsQuery` — the old `DashboardController.BuildBranchRowsAsync` moved and made set-based (4 queries total instead of 2 per branch). The controller's private method now just delegates. Same rows/order — checked against a SQL reproduction of the old logic.
- `Services/SentTasksQuery` — `TasksController.Sent` body + `TargetLabel()` moved here; `Sent` and `Details` call it.
- `site.css`: new tokens in both themes — `--rgb-success`, `--rgb-gold` (target line), `--rgb-sev-high/medium/low`, `--rgb-hero-from/to/muted`, `--rgb-heat-good/bad`. Chart.js loads only on this view; its colors are read from the CSS variables and the chart re-renders on `data-theme` change (MutationObserver).
- 72 English entries added to `SharedResource.en.resx`.

**Differences from the images (on purpose)**: no «تصدير PDF» button (phase note in the prompt); no search box / «رقيب» branding / sidebar changes (out of scope); no times or "جارية الآن"/"متابعة مخالفة" states in today's visits (no data); severity has 3 levels (no "حرجة"); overdue KPI subtitle = "N high severity" instead of "تحتاج تصعيد" (no escalation concept); open-tickets delta is an absolute count vs the start of the period, not a % vs last month; resolution delta is in days; "جدولة زيارة" goes to Visits/Index (there's no Visits/Create GET page); notes card titled "ملاحظات".

**Files:** new `Services/QualityDashboardService.cs`, `Services/BranchRowsQuery.cs`, `Services/SentTasksQuery.cs`, `Models/QualityManagerDashboardViewModel.cs`, `Views/Dashboard/_QualityManagerDashboard.cshtml`; changed `Controllers/DashboardController.cs`, `Controllers/TasksController.cs`, `Program.cs` (DI), `appsettings.json` (`Dashboard` section), `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`. No entity, migration or policy change.

**Build:** 0 warnings / 0 errors (`--no-incremental`).

**Verified** (app on :5199 against the local DB, headless Chrome via CDP screenshots, curl):
- QM: all 4 ranges return 200, no errors logged; light, dark, English (LTR) and 390px mobile screenshots compared to the images — layout/order/colors match; on mobile everything stacks, tables scroll inside their cards, no page-level horizontal scroll. The only Arabic on the English page is user data without `NameEn`/`TextEn`.
- CEO and OperationsManager (temporary accounts): old page (old header, no new sections); branch table numbers identical to the SQL reproduction of the old `BuildBranchRowsAsync`.
- Approve/Reopen from the dashboard on a temporary ticket: reopen without reason → error toast; with reason → Reopened + log with the reason + reopen notification to the resolver; approve → Closed + ClosedById + log; both return to the dashboard with the success toast; no antiforgery token → 400; CEO POST → AccessDenied.
- Tasks/Sent and Tasks/Details still 200 after the move.
- All temporary rows (2 users + roles, ticket #35, its 4 logs, notification #93) were deleted; DB counters back to the pre-test values.

**Not verified:** MaintenanceManager login (same code path as Operations); a DB with enough data for the "repeated No ×3" and "department due in 48h" notes to appear (both rules returned nothing on this DB — only the improvement note showed); the Visual Studio instance the user was running at the time (left untouched).

## QM dashboard: filters without a page reload + period filter scoped to two cards (2026-09-30)

**Request:** "لما اعمل اي فلتر في داش بورد ميعملش ريفرش للصفحه كلها… الجزء بس اللي بنعمل عليه فلتر", then mid-work: "عايز الفلتر بس على التشارت مؤشر الامتثال و اكثر المخالفات تكرار بس".

**What changed**
- **Period filter (?range) now drives only the compliance card and «أكثر المخالفات تكرارًا».** The 4 KPIs are fixed to the last `QualityManagerDashboardViewModel.KpiDays` = 30 days and say so ("… آخر 30 يوم", "عن 30 يوم فاتوا", …).
- **The compliance chart follows the filter** (was a fixed 12 weeks): week → 7 daily points, 30 days → 30 daily points, quarter → 13 weekly points, today → the last 7 days (a single day can't be a line; the big number is still today's). `ComplianceTrend` (`TrendPoint`) + `TrendBucketDays` replace `WeeklyTrend`/`WeeklyScorePoint`; a caption under the chart says what it shows.
- **No page reload:** new `DashboardController.QualityPart(part, range, city)` (ViewExecutiveDashboard + QualityManager only, else Forbid; unknown part → 400) returns only HTML fragments — `part=period` → `_QmPeriodParts` (`_QmRangeFilter` + `_QmCompliance` + `_QmTopViolations`), `part=branches` → `_QmBranchTable`. The dashboard script intercepts clicks on `[data-qm-filter]` links, fetches the part, swaps each `[data-qm-part]` element (DOMParser), `history.replaceState`s the URL (refresh and the Approve/Reopen Referer keep the filter), rewrites the other filter links' hrefs, re-runs `lucide.createIcons()` and redraws the chart from the canvas `data-*` attributes. Aborts an in-flight request of the same part; on any error it falls back to normal navigation (the links are real GETs, so no-JS still works).
- **Service split** (`QualityDashboardService`): `BuildPeriodAsync(range)` = `LoadComplianceAsync` + `LoadTopViolationsAsync`; `BuildBranchTableAsync(range, city)` = `BranchRowsQuery` + `LoadBranchTableAsync`; `BuildAsync` (first load) = those + `LoadKpisAsync` (30 days) + insights + decisions + `LoadNetworkAsync`. So a filter click only runs the queries of its own part.
- **View split:** the four filtered blocks became partials; the view's `@functions` moved to `Models/QmDashboardFormat.cs` (used with `@using static`). Chart.js now always loads on this page (the chart may appear after a filter change).
- 10 English entries.

**Files:** `Controllers/DashboardController.cs`, `Services/QualityDashboardService.cs`, `Models/QualityManagerDashboardViewModel.cs`, `Models/QmDashboardFormat.cs` (new), `Views/Dashboard/_QualityManagerDashboard.cshtml`, new partials `_QmRangeFilter`, `_QmCompliance`, `_QmTopViolations`, `_QmBranchTable`, `_QmPeriodParts`; `Resources/SharedResource.en.resx`.

**Build:** 0 warnings / 0 errors. **Verified** (headless Chrome driving the real page, with a `window` marker to prove no reload): clicking الربع / الأسبوع / اليوم updates the URL, the active button, the compliance value + caption + chart (30 → 13 points; "not enough audits" state when empty) and the violations header, while the KPI text stays identical; clicking a city filters the table (4 → 3 rows) and keeps `range` in the URL; the marker survived every click; no JS exceptions; `QualityPart?part=x` → 400, anonymous → login redirect.
**Not verified:** a non-QM role calling `QualityPart` (Forbid path — no temp account this time); English/dark after a swap (same partials as the first render).

## QM dashboard: «مؤشر الامتثال العام» = latest visit of each branch (2026-09-30, later)

**Request:** "عايز موشر الامتثال العام يكون عباره عن حاله الفروع كلها بناءا على اخر زياره لكل فرع" — reason given: one branch can be visited many times, so averaging every audit in the period gives a high but unrealistic number.

**What changed (`QualityDashboardService.LoadComplianceAsync`, `_QmCompliance.cshtml`, VM):**
- Value = average of each **active** branch's **latest** audit score (newest `SubmittedAt`, `Id` tiebreak — the same "latest" as the branch table's «آخر تقييم» and the old Home «متوسط السكور»). One vote per branch; branches never audited are left out. `BranchesInIndex` = how many branches are averaged (shown: "حسب آخر زيارة لـ N فرع"). `AuditsInPeriod` removed.
- The value no longer depends on `?range`. The period filter now drives: the delta (now vs the same snapshot at the start of the period — tooltip "الفرق عن بداية المدة"), and the chart = the snapshot at the end of each day (week / 30 days; today → last 7 days) or of each 7-day bucket (quarter). Captions: "حالة الشبكة في آخر كل يوم/أسبوع".
- Snapshot at T = average over active branches of their latest audit with `SubmittedAt < T` (UTC; bucket edges are Cairo midnights shifted by the current offset). All snapshots (chart points + now + period start) come from **one** query: `Audits.SelectMany(a => snapshotTimes.Where(t => a.SubmittedAt < t && !exists newer before t)).GroupBy(t).Average` — EF Core 8 translates the parameter list via OPENJSON (no aggregate-over-subquery problem, the subquery is in WHERE).

**Build:** 0/0. **Verified** against independent `ROW_NUMBER()` SQL on the local DB: current 95.27 → 95.3 over 4 branches (matches the old CEO page's 95.27%); the snapshot at the end of 2026-09-15 = 69.44 over 3 branches = the chart's 69.4 point; no delta shown because no branch had an audit before the period start (both 30 and 90 days) — correct. All 4 ranges return 200 with no errors logged.
**Not verified:** visual screenshot of the card after this change (text/values checked via the HTML only).

**Follow-up (2026-09-30, later):** "خلي الكروت ال 4 الصغيره تتغير بالفلتر برده" — the 4 KPIs follow `?range` again (the fixed-30-days change above is reverted; `KpiDays` removed). They're now their own partial `_QmKpis.cshtml` (`data-qm-part="kpis"`), included in `_QmPeriodParts`, and `BuildPeriodAsync` runs `LoadKpisAsync` with `vm.RangeDays`; the texts are back to the period-relative keys ("{0}% من الخطة", "عن بداية الفترة", "أسرع/أبطأ من المدة السابقة", "للتذاكر اللي اتحلت في المدة"). So the period filter now refreshes, without a reload: the range buttons, the compliance card (delta + chart — its big number stays "latest visit per branch"), the 4 KPIs and top violations. Build 0/0; headless-Chrome run: KPIs change per range (e.g. visits 4/9 for 30 days → 0/2 for the week → "مفيش زيارات مجدولة في المدة" for today), no reload, no JS errors.

## 2026-09-30 — QM dashboard: "slide" description on the 4 KPI cards

**Request:** hovering (or keyboard-focusing) الزيارات المنجزة / التذاكر المفتوحة / متجاوزة المهلة / متوسط زمن الحل should slide the card up and show a description panel. The lines appear one at a time. Pure CSS, transform/opacity only, card size unchanged, hover devices only, instant switch under prefers-reduced-motion, the ⓘ tooltip on متجاوزة المهلة removed, aria-describedby, description passed as a parameter. Target: `docs/design/qm-dashboard/kpi-slide-preview.png`.

**What was built:**
- New reusable partial `Views/Shared/_KpiCard.cshtml` + `Models/KpiCardModel.cs` — `KpiCardModel(Id, Title, Icon, IconChipClass, Description, Front, Href = null)`. `Description` is localized text with `|` between the lines (one `<span style="--i:n">` per line). `Front` is the card body under the title row (an `IHtmlContent`; `_QmKpis` builds it with Razor templated delegates `Func<object?, IHtmlContent> x = @<text>…</text>`). `Href` null → a `<div tabindex="0">` (متوسط زمن الحل has no link).
- The back face is `aria-hidden` (so the link's accessible name stays just the card), and the card has `aria-describedby="kpi-desc-{Id}"` pointing at the `<p>` inside it. Screen readers get the description through that.
- `_QmKpis.cshtml` now renders the 4 cards through `_KpiCard`. The overdue card's `title` tooltip + ⓘ icon are gone, and its resx entry ("المهلة (DueDate) بتتحدد بس…") was removed. There are 4 new resx entries — each whole description is one key with `|` separators, so the English can break its lines on its own.
- `site.css` `.kpi-slide*` block (after the light-mode card elevation rules):
  - The front face stays **in the flow** (it sets the card's size — the spec said both faces absolute, but then the card would collapse). The back face is absolute with `inset: 0`, parked at `translateY(100%)`, and uses the hero gradient (`--rgb-hero-from/-to`, 160deg, same as `_QmCompliance`).
  - Title in `--rgb-side-accent` (brand teal #2fd3b3, the same in both themes). Text is white.
  - Hover inside `@media (hover: hover)` and `:focus-visible` (outside that media query, so the keyboard works everywhere): front → `translateY(-100%)`, back → `0`, both 350ms `cubic-bezier(.2,.8,.2,1)`. Spans fade from opacity 0 + 6px, `transition-delay: calc(150ms + var(--i) * 80ms)`. Border → `--rgb-side-accent`. The generic 1px `a.rounded-2xl:hover` lift is switched off on these cards.
  - Selectors are prefixed `:root main` to out-rank `:root[data-theme="light"] main .rounded-2xl` (transparent border in light mode).
  - Reduced motion: handled by the existing global `html * { transition: none !important }` rule → instant switch.
  - **Narrow cards:** `.kpi-slide` has `container-type: inline-size`. With the sidebar open on a ~1500px screen the QM grid makes these cards only ~192px wide (the preview assumed ~530px). At 12.5px/1.75 the text ran to 6 lines and got cut off, so `@container (max-width: 300px)` switches to 11px / 1.55 / 12px padding / max 5 lines. Arabic uses ≤ 4 lines and English uses up to 5. Wider cards keep the spec's 12.5px / 1.75 / max 4 lines.

**Files:** `Models/KpiCardModel.cs` (new), `Views/Shared/_KpiCard.cshtml` (new), `Views/Dashboard/_QmKpis.cshtml`, `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`.

**Build:** 0 warnings / 0 errors. **Verified in Chrome (Debug, :5055):**
- All 4 cards are rendered (3 `<a>` + 1 `<div>`), and each `aria-describedby` points to an id that exists. The ⓘ icon is gone.
- Card sizes are identical before and after the flip (192×159 / 192×141).
- The back face looks right in dark + light, in Arabic + English.
- Every description fits at the narrow width.
- The animation rules are loaded (350ms cubic-bezier, staggered delays).

**Not verified:**
- The actual animation (slide + staggered lines). The test machine reports `prefers-reduced-motion: reduce`, so only the instant switch could be seen.
- Real mouse hover on each card. Synthetic hover was unreliable in the test tab, so the screenshots used a temporary injected class that mirrors the hover rules. One real hover on الزيارات المنجزة did flip it.
- Touch devices.
- The wide (spec-size) layout under lg.

## 2026-10-01 — Score badges/colors use the new ScoreRating tiers

All dashboard score coloring now goes through `Services/ScoreRating.cs` (≥90 / ≥80 green, ≥75 amber, <75 red, decided on the displayed value). This replaces the old 85/60 `score-good/-mid/-bad` switches in `DashboardViewModels.cs`, the inline ones in `Dashboard/Index.cshtml` and `SupervisorHome.cshtml`, the QM branch-table bar (was target-relative `QmDashboardFormat.ScoreVar`, removed), and the QM «ترتيب الشبكة» word (was `RatingKey` 90/85/75/"يحتاج تحسين", removed). The heatmap (`Heat`, target-relative category shading) and the "الهدف: أكثر من 85%" caption on Dashboard/Index were left as they are: the caption is an open product question. Full details, the file list and verification status are in `audit-report-pdf.md` → "2026-10-01 — New 4-tier score rating scale". Build: 0 warnings / 0 errors. Not verified in a browser.

## 2026-10-02 — Audits from templates with IncludeInScoring = false are left out of every score

**Request:** a template flag «يُحتسب في سكور الفرع والمؤشرات». When it is off, that template's audits must not count in any score, average, chart, KPI or branch ranking, but they still show normally as audits. Full feature notes: `questions-templates.md` (same date).

**What was built:** one rule, `Application/Audits/AuditRules.Scored()` (`a.Template.IncludeInScoring`). Where it applies:
- `BranchRowsQuery.LatestAuditsPerBranch` (both the outer set and the correlated "newer audits" count). This feeds the branch «آخر تقييم» / last report link / last visit date on Dashboard/Index, BranchesOverview and the QM branch table, plus the top/bottom-3 rankings and «متوسط السكور», QM sparklines, the heatmap, and the «تكرار نفس المخالفة» and «أكبر تحسن» insights.
- `QualityDashboardService.LoadComplianceAsync` (both sides of the snapshot "latest" test) and `LoadTopViolationsAsync` (`ans.Audit.Template.IncludeInScoring`).
- `DashboardController.Index` score trend; `BranchHome` health / last score / trend; `SupervisorHome` «متوسط آخر التدقيقات» (now its own query — the «أحدث الزيارات» table still lists the last 5 audits of any template).
- `AuditsController.Index` «المتوسط» (the rows still list everything, with a «غير محتسب» badge).
- Calling `Scored()`/`NotRetired()` *inside* a LINQ lambda does NOT translate. They're hoisted into a local `IQueryable` variable first (EF inlines captured queryables).

**Deliberately not filtered:**
- Lists and single-audit displays: Audits/Index rows, History, the report/PDF, Dashboard/Index «أحدث عمليات التدقيق», the QM «زيارات اليوم» score chip, the Visits list score.
- Visit counts: QM «الزيارات المنجزة», SupervisorHome «زيارات هذا الشهر» (visits, not scores).
- All ticket KPIs, and ticket severity escalation in `SubmitAuditCommandHandler` (tickets "work as before").
- `BranchesController` has no score aggregate (only an audit count on its delete page).

**Trade-off:** «آخر زيارة» on branch rows is now the date of the last *scored* audit (it belongs to the same audit as the score and the report link).

**Build:** 0/0. **Verified:** see `questions-templates.md` 2026-10-02 (compliance 95.3 → 100.0 and 4 → 3 branches, the Audits average matches SQL, BranchesOverview). **Not verified:** BranchHome, SupervisorHome and the CEO/Ops `Index.cshtml` under their own roles; no browser screenshots.

## 2026-10-02 — «مراقبة الفروع»: BranchesOverview rebuilt as a branch monitor

**Request:** redesign `Dashboard/BranchesOverview` to match `docs/design/branch-monitor/branch-monitor-mockup.png`. Keep the route and `ViewExecutiveDashboard`, add a sidebar item, extend `BranchRow`/`BranchRowsQuery` without N+1, client-side search/filter/sort, subtle motion (off under reduced motion), task buttons that use the existing task system, for department managers only.

**What was built**
- **Data (`Services/BranchRowsQuery`, `BranchRow`):** + `BranchCode`, `BranchManagerPhone` (replaces `BranchManagerEmail`, which only this page used), `PreviousScore` (+ computed `ScoreDelta`), `OpenTasksCount` (WorkTasks with `BranchId` = branch and `Status != Done`, so both «فرع معين» and «كل الفروع» copies count), `DaysSinceLastVisit` (`AppClock.Today` − last scored `VisitDate`, null = never). Last + previous audit come from one `LatestAuditsPerBranch(context, 2)` query (scored audits only, so `IncludeInScoring = false` audits never count). 5 SQL queries + the Identity role lookup, whatever the branch count. Dashboard/Index and the QM branch table get the same rows (the extra fields are unused there).
- **`DashboardController.BranchesOverview`:** same route + policy; sets `CanCreateTasks` (`ManagedDepartmentId != null`, TasksController's rule) and `CanViewReports` (`ViewAnyVisit` via `IAuthorizationService`).
- **`BranchesOverviewViewModel`:** KPIs computed from the rows. Total; average of last scores; delta = **mean of per-branch (last − previous)** over branches that have both («عن الزيارة السابقة»; the mockup's "vs last month" has no data behind it); «تحتاج متابعة» = ScoreRating `HighRisk` on the whole-number score (= below 75, no new threshold); «زيارات متأخرة» = `> LateVisitDays` (30) or never visited.
- **View `Views/Dashboard/BranchesOverview.cshtml` (rewritten):** header + «مهمة لعدة فروع» (→ `Tasks/Create?target=AllBranches`); 4 KPI cards (2 columns on phones, 4 on xl, icon tile hidden < sm); toolbar (search on name/code/manager, city segmented filter from the data, sort: lowest score [default, never-audited first] / oldest visit / name); grid 1/2/3/4 columns (md/lg/xl). Card: status-colored top bar, name, `Code` · pin City (code in `<span dir="ltr">`), SVG ring (same round-cap geometry as `ScoreRing`, theme colors) or «لا توجد زيارات», **ScoreRating label/color** (ممتاز / جيد جداً / جيد / خطورة عالية, not the mockup's «يحتاج متابعة/حرج», which would have needed new tiers), delta chevron, pulsing «زيارة متأخرة» chip (also shown for never-visited, to match the KPI), last visit date (`d MMMM`, ar-EG/en-US) + «منذ N يوم» (a link to the last report for `ViewAnyVisit`), manager box (initials avatar, name, phone, `tel:` button; «لا يوجد مدير» when none), tickets chip (→ `Tickets/Branch`) + tasks chip, and actions «مهمة جديدة» (disabled with a tooltip when the branch has no manager, because the server would refuse it) + «التفاصيل» (last report, else the branch's tickets). No branch detail page exists, and `Branches/Edit` is admin-only.
- **Modal «مهمة جديدة»:** title/description/due date, POSTs to `TasksController.Create` with `target=Branch`, `branchId`, `returnUrl` = this page. Esc/backdrop/× close it, focus goes to the title and returns to the button.
- **`TasksController`:** GET `Create(target?, branchId?)` preselects; POST `Create(..., returnUrl)` — `Url.IsLocalUrl` only; success → `LocalRedirect` + the usual toast; validation errors → `ToastError` (joined messages) + `LocalRedirect`. Without `returnUrl` the behavior is unchanged. All recipient/permission rules untouched.
- **Sidebar (`_Layout`):** «مراقبة الفروع» (`eye`) under «لوحة القيادة» for fullAdmin roles and CEO; «لوحة القيادة» no longer lights up on BranchesOverview.
- **`site.css` `.bm-*` block (end of file):** card `--st` = ScoreRating token. Hover/focus-within: `translateY(-6px)`, border + glow in `--st`, action row opens (max-height/opacity 250ms); always open on `(hover: none)` or `< 768px`. Load: cards fade/slide in with a 45ms stagger (capped at 16), rings sweep (`stroke-dasharray` keyframe), KPI numbers count up (JS; the final value is in the HTML). `prefers-reduced-motion`: animations off, no lift; the global rule already removes transitions. Light theme: own surface + shadow (no `.rounded-2xl`, so the light-mode transparent-border rule doesn't apply).
- 25 English entries in `SharedResource.en.resx`.

**Files changed:** `Services/BranchRowsQuery.cs`, `Models/DashboardViewModels.cs`, `Controllers/DashboardController.cs`, `Controllers/TasksController.cs`, `Views/Dashboard/BranchesOverview.cshtml`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`. No entity, migration or policy change.

**Build status:** `dotnet build BranchAudit.sln`: 0 warnings / 0 errors.

**Verified** (app on :5199, local DB, seeded QualityManager, Chrome + curl):
- The page renders 4 cards in dark/light, Arabic/English (LTR) and at 390px (iframe): 1 column, 2-column KPIs, action row visible, no horizontal scroll. Hover lift, glow and action row work with a real mouse hover.
- Open-task counts match SQL (branches 4 and 8 → 1 each). Search (by manager name), city filter, the 3 sorts and the «لا توجد فروع مطابقة» state all work through the real controls.
- The modal opens with branch + manager filled in. POST with a local returnUrl → 302 back + success toast. Missing title, or a branch with no manager → 302 back + error toast. `https://…`, `//host`, `/\host` → ignored (Details). No antiforgery token → 400. `?target=AllBranches` preselects.
- With `ManagedDepartmentId` temporarily NULL: no task buttons and no modal, and GET/POST `Tasks/Create` → AccessDenied. Restored to 4 afterwards.
- All test rows deleted (WorkTasks 37–43, Notifications 96–102). DB counters are back to the pre-test values.
- Testing gotcha: Git Bash rewrites `name=/path` curl args into Windows paths. Use `MSYS_NO_PATHCONV=1`.

**Not yet verified:**
- A CEO account (no temp account this time): the code path is `CanCreateTasks` false + `CanViewReports` false, so no task buttons and no report links.
- The ring/count-up/stagger animations as motion (only their final states were seen), and the reduced-motion case.
- A real touch device; the manager phone/`tel:` button (no seeded manager has a phone number); a city with no branches left after search.

## 2026-10-02 — «ملف الفرع»: branch profile page (Dashboard/Branch/{id})

**Request:** replace "branch name → last audit report" on the «مراقبة الفروع» card with a full branch profile page: branch info + score ring, manager contact (call / WhatsApp / email), KPI tiles, score trend, actions, and the branch's visits with the Visits/Index filters (reusing `VisitListQuery`, branch forced server-side). The earlier card request's PhoneLinks helper and "next visit" rule didn't exist yet, so they were built here (user's choice).

**What was built**
- **`DashboardController.Branch(int id, [FromQuery] VisitListFilter filter, string? returnUrl)`** → `/Dashboard/Branch/{id}`, `ViewExecutiveDashboard` (SystemAdmin never has it). Inactive/missing branch → 404; `IBranchAccessService.CanAccessBranchAsync` false → Forbid (every role with this policy has full access today, so this is defense in depth). `returnUrl` kept only if `Url.IsLocalUrl`, else `/Dashboard/BranchesOverview`.
- **Top section (`BranchProfileViewModel`):**
  - Header: name (`UiLanguage.Pick`), code, city, address. Big ring = last **scored** audit (newest `SubmittedAt`, same rule as the card), ScoreRating pill on the whole number, delta vs the previous scored audit, «عرض آخر تقرير» for `ViewAnyVisit`.
  - Manager box: initials avatar, name, phone, email, and call / WhatsApp / email buttons from **`Services/PhoneLinks`** (`Tel`, `WhatsApp`, `Mail`; null = no button). WhatsApp: digits only; `00…` → international; a local Egyptian mobile `01xxxxxxxxx` gets `20`. «لا يوجد مدير» when there's no manager.
  - KPI tiles: average score of scored audits in the **selected period** (the visits filter's 7/30/90/all, as "last N days" by `Audit.VisitDate`) + how many audits that is; completed visits in the period (`VisitQueries.WithStatus(Completed)`); last visit = latest audit of **any** template (links to the report for `ViewAnyVisit`); next visit = earliest **`VisitQueries.UpcomingForBranch`** (new: not cancelled, not completed, `ScheduledDate >= AppClock.Today`); open tickets (→ `Tickets/Branch`); open tasks (`WorkTask.Status != Done`, same as the card).
  - Score trend: Chart.js line, last 10 scored audits, oldest first; line = `--rgb-accent`, each point colored by its ScoreRating token (`--rgb-success/-warning/-danger`, read with `getComputedStyle`), so it follows the theme at load. Fewer than 2 audits → empty state.
  - Actions: «مهمة جديدة» (department managers; disabled when the branch has no manager), «جدولة زيارة» (`ManageVisits`; the Visits create modal with this branch preselected).
- **Visits section:** filters (search, supervisor, template, period), status tabs (الكل / تمت / اليوم / قادمة / فائتة — no «ملغية»: `VisitListQuery` excludes cancelled visits), 25 per page, all GET and shareable. See `visits-audits.md` for the query details.
- **Shared task modal:** the «مهمة جديدة» modal + its JS moved out of `BranchesOverview.cshtml` into `Views/Dashboard/_BranchTaskModal.cshtml` (model = returnUrl). It's used by both pages and behaves the same.
- **«مراقبة الفروع» card:** the name, the ring and «التفاصيل» link to the profile (`?returnUrl=` = the monitor URL). The card's search/city/sort now live in the URL (`?q=&city=&sort=`, `history.replaceState`) and are restored on load, so the back link restores the same view. «التفاصيل» used to go to the last report or the branch's tickets. The «آخر زيارة» row still links to the last report. `tel:` now comes from `PhoneLinks.Tel` (same output as before).
- **Other links:** the branch name in the QM dashboard branch table (`_QmBranchTable`) and in the CEO/Ops `Index.cshtml` branch table now links to the profile (both pages are `ViewExecutiveDashboard`, so every viewer passes). The heatmap rows still link to the audit report. Sidebar: «مراقبة الفروع» stays lit on `Dashboard/Branch`.
- `site.css`: new `.bp-*` block (card, big ring, tiles) + `.bm-name` / `a.bm-ring` link styles. 21 new English entries in the resx.

**Files changed:** `Controllers/DashboardController.cs`, `Controllers/VisitsController.cs` (option loading moved), `Services/VisitListQuery.cs`, `Services/VisitQueries.cs`, `Services/PhoneLinks.cs` (new), `Models/DashboardViewModels.cs`, `Models/VisitsViewModels.cs`, `Views/Dashboard/Branch.cshtml` (new), `Views/Dashboard/_BranchTaskModal.cshtml` (new), `Views/Dashboard/BranchesOverview.cshtml`, `Views/Dashboard/_QmBranchTable.cshtml`, `Views/Dashboard/Index.cshtml`, `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`. No entity, migration or policy change.

**Build:** `dotnet build BranchAudit.sln`: 0 warnings / 0 errors.

**Verified** (app on :5199, local DB, seeded QualityManager, curl + Chrome):
- `/Dashboard/Branch/4` and `/8` → 200. Inactive/missing ids (2, 5–7, 9–12, 999) → 404. Anonymous → Login.
- The visits list matches `Visits/Index?branchId=…&period=all` row for row (branch 4: 1, branch 8: 2). `?branchId=8` on branch 4's page is ignored. Export (`Visits/Export?branchId=4`) → 200 CSV.
- `returnUrl` = `https://evil.com`, `//evil.com`, `/\evil.com` → the back link falls back to `/Dashboard/BranchesOverview`.
- Rendering checked: dark + light, Arabic + English (LTR), 390px iframe (no horizontal scroll, table hidden, visits shown as cards). Trend points are colored by tier. No console errors.
- The task modal and the visit modal both open with branch 8 prefilled and `returnUrl` = the filtered profile URL.
- Monitor round trip: search «مهن» + sort by name → URL `?q=…&sort=name` → the name link carries it as `returnUrl` → the profile's back link restores the search text, the sort and the 1 visible card.

**Not verified:**
- Actually submitting a task / visit / cancel from the profile (no data was written; the forms post to the existing, unchanged actions).
- A CEO account (no buttons and no report links expected), and the Forbid branch (no restricted role has this policy).
- WhatsApp/call buttons with a real phone number (no seeded manager has one; only the email button showed).
- Chart colors after a live theme toggle: they're read at load, so they stay stale until a reload, same as BranchHome.

## 2026-10-02 — «صفحة مدير الفرع»: Dashboard/BranchHome rebuilt (docs/design/branch-manager-home)

**Request:** rebuild BranchHome to match `docs/design/branch-manager-home/branch-manager-home-mockup.png`. Keep the route, the `ViewTickets` policy and the "no branch linked" state; branch = caller's `ManagedBranchId` only. Hero (greeting + rank, last visit, open tickets, tasks), «مطلوب منك النهارده» from `IMyWorkService`, «بنود بتتكرر في فرعك» with the shared severity rule, category scores, an opt-in «الزيارة القادمة» (new `CompanySettings` flag), «تواصل سريع». Remove the donut and the «أحدث التذاكر» table, «قضية» → «تذكرة», subtle motion, fixed query count.

**What was built**
- **`Services/BranchHomeService`** (`IBranchHomeService`, scoped) builds `BranchHomeViewModel` (new file `Models/BranchHomeViewModels.cs`; the old class was removed from `DashboardViewModels.cs`). The controller action is now a few lines; `?branchId=` is ignored (verified).
  - **Greeting:** first word of `FullName`; `AppClock.Now.Hour < 12` → «صباح الخير», else «مساء الخير». Ring = last **scored** audit (newest `SubmittedAt`, then `Id`). **Rank** = 1 + branches whose latest scored audit (`BranchRowsQuery.LatestAuditsPerBranch(…, 1)`, active branches) is strictly higher — ties share a rank; Y = branches that have one. «عندك N حاجات» = number of items that qualify for «مطلوب منك» (before the cap of 6).
  - **KPIs:** last score (1 decimal) + delta vs the previous scored audit (▲/▼/=); open tickets (not Closed/Rejected) + overdue via `Ticket.IsOverdue` itself (a `Ticket` built in memory from DueDate/Status); pending tasks + due today, from the inbox items.
  - **«مطلوب منك النهارده»:** `IMyWorkService.GetItemsAsync` (same source as «مهامي») re-ordered: overdue tickets → Reopened → tasks due today → tickets due within 2 days → other pending tasks; within a group soonest due, then oldest. **Tickets with no deadline that aren't reopened/overdue are not listed** (the spec's buckets) — they still count in «تذاكر مفتوحة» and the week bar; visits are never listed. `MyWorkItemViewModel` gained `TicketStatus`, `Severity`, `BranchId`, `AssignedToDepartmentId`, `DepartmentName`, `ReopenReason` (latest `Reopened` status-log note, correlated subquery inside the existing tickets query) and `SenderName` (one extra users query, only when there are tasks). Ticket button = «رفع صور الإصلاح» / «إعادة الرفع» only if `TicketsController.CanResolveTicket` (now `internal static`) allows it, else «عرض». The button opens the **existing** `Tickets/_CloseTicketModal` partial rendered on this page (Resolve redirects back via Referer). Task button = «تم التنفيذ» POST to `TasksController.Complete`, which now takes an optional local `returnUrl` (non-local → ignored, old behavior).
  - **Week bar:** X = distinct tickets this user moved to Resolved (`TicketStatusLog`) + tasks they completed, since `AppClock.WeekStart` (new; the week starts **Saturday**, `AppClock.FirstDayOfWeek`) converted with the new `AppClock.StartOfDayUtc`; Y = X + inbox items (tickets + tasks).
  - **Recurring items:** negative answers in the last ≤5 scored audits; questions failed in ≥2, top 5 by count (then most recent failure, then id); dots newest first. «التكرار الجاي = خطورة X» only for `IsTicketTrigger` questions and only when `TicketSeverityRules.NextEscalation(negatives so far at this branch, DefaultSeverity)` is higher — "so far" counts **all** audits at the branch, exactly like `SubmitAuditCommandHandler`'s `OccurrenceCount`.
  - **`Application/Tickets/TicketSeverityRules`** (`ForOccurrence`, `NextEscalation`) — the rule moved out of `SubmitAuditCommandHandler.CalculateSeverity`, which now calls it. Thresholds unchanged.
  - **Categories:** `AuditCategoryScore` of the last vs previous scored audit, matched by `CategoryId`, else by Arabic name; sorted by score desc; bar + % colored by `ScoreRating` (whole number).
  - **Next visit:** only when `CompanySettings.ShowNextVisitToBranchManager`; earliest `VisitQueries.UpcomingForBranch`; «لا توجد زيارة قادمة مجدولة لفرعك.» when none.
  - **Contacts:** active QualityManagers (role), then the manager of each department routed to one of this branch's open tickets («{dept} · مسؤول عن N تذاكر مفتوحة»; a department without a manager is listed without buttons). WhatsApp/call from the existing `Services/PhoneLinks` (01XXXXXXXXX → wa.me/201XXXXXXXXX); missing data → no button.
  - **«كل الزيارات ←»:** shown only when the viewer has `ViewExecutiveDashboard` (→ branch profile). **A BranchManager has no audit list/report page at all, so the link is hidden for them** — giving them one is a policy decision that was not made here.
- **View `Views/Dashboard/BranchHome.cshtml`** rewritten; the header keeps «تذكرة جديدة» (`CreateTickets`). The score-trend chart is gone too (not in the mockup) and Chart.js is no longer loaded on this page.
- **`site.css` `.bh-*` block** (end of file): lg = hero grid (greeting 1.4fr + 3 KPIs) over main 3fr / side 2fr; below lg the wrappers are `display: contents` and `order` gives greeting → todo → KPIs → categories → recurring → contacts. The greeting uses the `--rgb-hero-*` tokens (white text in both themes); the ring reuses `.bm-ring`. Motion: ring sweep, KPI count-up (JS; the final value is in the HTML), row fade-in stagger (70ms), progress/category bars fill, row hover lift −2px; all off under `prefers-reduced-motion`.
- **Admin hub:** «صفحة مدير الفرع» card (QualityManager, `ManageCompanySettings`) with a checkbox + hint → `CompanySettingsController.UpdateBranchManagerHome`; `ICompanyLogoService.Get/SetShowNextVisitToBranchManagerAsync`; `AdminViewModel.ShowNextVisitToBranchManager`.
- **Migration `AddShowNextVisitToBranchManager`** (one `AddColumn<bool>` with `defaultValue: false`, read before accepting; `HasDefaultValue(false)` in `CompanySettingsConfiguration`), SQL in `sql/AddShowNextVisitToBranchManager.sql`.
- **Terminology:** «قضية» → «تذكرة» in `Tickets/Create.cshtml`, `TicketsController` messages, the `Departments/Index|Edit` hints, doc comments, and their resx keys (English "issue" → "ticket"). The unused «قضايا…» resx entries of the old page were removed. 51 new English resx entries.

**Files changed:** `Domain/Common/AppClock.cs`, `Domain/Entities/CompanySettings.cs`, `Application/Tickets/TicketSeverityRules.cs` (new), `Application/Audits/Commands/SubmitAudit/SubmitAuditCommandHandler.cs`, `Infrastructure/Persistence/Configurations/CompanySettingsConfiguration.cs`, `Infrastructure/Migrations/20261002175327_AddShowNextVisitToBranchManager*.cs` (+ snapshot), `sql/AddShowNextVisitToBranchManager.sql` (new). WebApi: `Services/BranchHomeService.cs` (new), `Services/MyWorkService.cs`, `Services/CompanyLogoService.cs`, `Models/BranchHomeViewModels.cs` (new), `Models/DashboardViewModels.cs`, `Models/TasksViewModels.cs`, `Controllers/DashboardController.cs`, `Controllers/TicketsController.cs`, `Controllers/TasksController.cs`, `Controllers/CompanySettingsController.cs`, `Program.cs`, `Views/Dashboard/BranchHome.cshtml`, `Views/Dashboard/Admin.cshtml`, `Views/Tickets/Create.cshtml`, `Views/Departments/{Index,Edit}.cshtml`, `Authorization/Policies.cs` + `Models/{Departments,Tickets}ViewModels.cs` (comments only), `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`. No policy change.

**Build status:** `dotnet build BranchAudit.sln`: 0 warnings / 0 errors. `dotnet ef migrations has-pending-model-changes`: no changes.

**Verified** (app on :5199 against a restored **copy** of the local DB, dropped afterwards; the real DB was not touched and doesn't have the new migration yet — it applies on the next startup). Logged in as the real BranchManager of branch 8 (on the copy only, that account got the dev password hash). curl + Chrome:
- Real data: ring 100%, rank «1 من 4» (three branches tie at 100 — matches SQL), open 5 / overdue 0, Q017 failed in 2 of the last 4 scored audits → «التكرار الجاي = خطورة عالية» (2 negatives so far, trigger question — matches the rule), categories with «=» deltas, QM contact with wa.me/201… + tel:.
- With test rows added on the copy (overdue ticket, Reopened ticket with a log note, ticket due tomorrow, task due today, task due in 3 days, a department-routed ticket): order overdue → reopened (with the rejection reason) → task today → ticket tomorrow → other task; resolve buttons only for the 3 own tickets; the routed ticket's department manager shows in contacts with «مسؤول عن تذكرة مفتوحة».
- «تم التنفيذ» → 302 back to BranchHome + toast; `returnUrl=https://evil.com` → ignored (→ Tasks); no antiforgery token → 400. Resolve (multipart, from the page) → 302 back, ticket Resolved, week bar 0/5 → 3/5. In Chrome the popup opens with the right ticket id.
- Setting: the QM saves it (DB = 1); a BranchManager POST → AccessDenied; next-visit row «الزيارة القادمة · 6 أكتوبر / بعد 4 أيام». QM opening BranchHome → empty state. `?branchId=4` ignored.
- Queries: 22 SQL commands for the page's own data (one per section, none per item; +1 when tasks exist) plus the layout's sidebar/bell queries — 30 for the whole request.
- Chrome: dark + light at 1440px (close match to the mockup), 390px iframe (greeting → todo → KPIs → categories → recurring → contacts, no horizontal scroll, row buttons full width), English UI via the language cookie, no console errors.

**Not yet verified:**
- The animations as motion (only final states were seen) and the reduced-motion case; real touch devices.
- The morning greeting (tested in the evening) and a week boundary (Saturday).
- A user who is both a BranchManager and a department manager (their department-routed tickets would appear with resolve buttons — code path exists, not exercised).
- The Admin hub card in the browser (checked via HTML + POST only); Tickets/Create after the «تذكرة» rename (keys renamed, page not opened).

**Follow-up (same day):** the WhatsApp buttons on BranchHome and the branch profile used Lucide `message-circle` (Lucide has no brand icons), so they didn't look like WhatsApp. They now use the real logo from `Views/Shared/_WhatsAppIcon.cshtml` (inline SVG, Simple Icons path, CC0) with a `.bm-call-wa` brand-green style (`site.css`). Build 0/0. Not checked in the browser.

## 2026-10-02 — Employee Assessments on BranchHome, «مراقبة الفروع» and the branch profile

**Request:** (docs/design/assessments/PROMPT.md, mockup 5) a «تقييماتي» card on BranchHome, a hero tile «آخر امتحان», open exam assignments in «مطلوب منك النهارده», and a read-only «آخر امتحان: X%» on the monitoring card and branch profile. Full feature: `assessments.md`.

**What was built**
- `BranchHomeService`: when the viewer passes `Policies.TakeAssessments`, `vm.Assessments = IAssessmentReadService.BuildHomeCardAsync` (current exam: running → open, late first then soonest due → waiting for release; last 3 released results). `BuildTodo`: an exam enters the list when late (priority 0, with overdue tickets) or due within 2 days (priority 3); row action `StartExam` / `ContinueExam` → `MyAssessments/Exam/{id}`, meta «N سؤال · M دقيقة · آخر ميعاد …». `WeekTotal` now counts only tasks + tickets (exams aren't in WeekDone either).
- `Views/Dashboard/BranchHome.cshtml`: «آخر امتحان» replaces the «مهام مطلوبة» KPI when the card exists (as in the mockup; pending tasks remain in «مطلوب منك» and the sidebar badge); `_MyAssessmentsCard.cshtml` at the top of the side column (`.bh-assess`, order 2 on small screens = right after the todo list).
- `BranchesOverviewViewModel.LastExamByBranch` / `BranchProfileViewModel.LastExam` from `AssessmentQueries.LastResultByBranchAsync` (2 queries, current manager, released results only) → a small line under the manager's name. No score, KPI, ranking or chart reads exam data.

**Files:** `Services/BranchHomeService.cs`, `Models/BranchHomeViewModels.cs`, `Models/DashboardViewModels.cs`, `Controllers/DashboardController.cs`, `Views/Dashboard/{BranchHome,_MyAssessmentsCard (new),BranchesOverview,Branch}.cshtml`, `wwwroot/css/site.css` (`.as-home*`, `.as-mini`).

**Build:** 0 warnings / 0 errors. **Verified** (DB copy, see assessments.md): the card, tile and todo row render for a real branch manager (Chrome screenshot ≈ mockup 5); monitoring ring scores and all QM dashboard percentages identical before/after exams were taken; profile and cards show «آخر امتحان». **Not verified:** a branch manager without any assignments (empty state — code path only); the card in light theme.

- **2026-10-02:** BranchHome title is now «لوحة تحكم فرع X» / "X Branch Dashboard" — resx format `لوحة تحكم {0}` split at `{0}` so the accent span holds `Services/BranchDisplay.WithPrefix(name)` (adds «فرع»/"Branch" via resx `BranchDisplay|فرع {0}` unless the name already starts with «فرع» / ends with "Branch"); old key `لوحة تحكم` removed. Build 0/0; not checked in the browser.

## 2026-10-08 — Operations Manager home («لوحة مدير التشغيل») + «صندوق القرارات» — NOT RUN

**Request:** a decision-first home for the Operations Manager. It answers three questions in order: what decisions are waiting for me, how the money is going, how the branches are doing. «صندوق القرارات» is also added to the QualityManager home. Step 1 was a static mockup, `docs/design/operations-manager/home-mockup.html`, approved by the user before this build.

**Route / landing:** unchanged. `RoleLandingPage` still sends Ops to `Dashboard/Index`. `DashboardController.Index(range, city, dtab)` checks QualityManager first, as before, then **OperationsManager → `View("OperationsHome", …)`**. CEO and MaintenanceManager keep `Index.cshtml`. No new route or policy.

**Page (`Views/Dashboard/OperationsHome.cshtml`, `Services/OperationsHomeService`). The layout is fixed: every section always renders, with an empty state.**
1. **Top line:** the date, then «مصروف الصيانة X% من ميزانية الشهر», or «لم تُحدد الميزانية» when no budget is set.
2. **Header:** the shared `_HomeHeader` (Variant Row).
   - **Ring:** the mean of each active branch's average scored-audit score this business month (`Audit.VisitDate` in the month, `AuditRules.Scored`). Each branch counts once. «—» if there are no audits. The tone comes from `ScoreRating`.
   - **Action line:** only non-zero items. Approvals awaiting (red if the oldest is > 24 h), approved-unpaid invoices, tickets ready to close, own overdue tasks. Two are shown, then «+n». With nothing, «مفيش حاجة مستنياك دلوقتي».
   - **4 cards:**
     - «بانتظار اعتمادك»: `AwaitingOperationsAsync`. The sub-line gives the age of the oldest item.
     - «جاهزة للإغلاق»: the inbox's closing total, split maintenance / regular.
     - «مصروف الشهر»: `SpendAsync`, as a % of `MonthBudgetAsync`.
     - «متوسط وقت اعتمادك»: `ApproverDecisionHoursAsync`, «—» if there are no decisions.
3. **Main column:** `_DecisionInbox` (below).
4. **Side column, in this order:**
   - «مهامي»: `MyTasksQuery`, plus the sub-list «كلّفت بيها غيرك — متأخرة» (`SentTasksQuery` rows with `IsOverdue`, days late).
   - «الميزانية»: `SpendBreakdownAsync` paid / approved-unpaid, and the remaining budget. «تقدير آخر الشهر» = `MonthEndProjection`, labelled «تقدير», «—» for the first 3 days, red when above the budget.
   - «مستنية الدفع»: `ApprovedUnpaidAsync`, all dates, maintenance invoices only, with a link to the «دفع» tab.
   - «تنبيهات النظام»:
     - A branch with work orders at stage 6–7 and no active BranchManager (`ActiveBranchManagerIdsAsync`), listing the work orders.
     - `BackfillCandidates` count (`BackfillWorkOrders`).
     - `IDepartmentSetupService` maintenance warnings.
     - Links show only when the viewer may open the target page.
5. **Bottom: «الفروع تحت المتابعة».** Every active branch (`BranchRowsQuery`), with these columns:
   - Name → `Dashboard/Branch`.
   - Manager.
   - Last audit score → `Audits/Details`.
   - Open tickets → `Tickets/Branch`.
   - Overdue tickets: `Ticket.IsOverdue` on open tickets, the same as BranchHome; links to `Tickets/Branch`.
   - Maintenance spend this month: `SpendByBranchAsync`; links to `MaintenanceInvoices?branchId`.

   **Risk order:** overdue tickets descending → last audit score ascending, with branches that have no audit last → open tickets descending → name. A chip shows why a branch ranks where it does: «N متأخرة», «بدون تدقيق», or «تقييم منخفض» (HighRisk tier, below 75).

**«صندوق القرارات» (`Views/Shared/_DecisionInbox.cshtml`, `Services/DecisionInboxService`, `Models/DecisionInboxModels.cs`). It only lists items; every button posts to the existing action.**
- **Tabs, by policy:**
  - «عروض أسعار» and «فواتير»: `ApproveMaintenanceSpend`.
  - «إغلاق»: `ValidateTickets`.
  - «دفع»: `ManageMaintenanceFinance`, Ops only — the QM never sees it.
  - Switching tabs happens in the browser. `?dtab=` is kept in the URL, so the redirect after an action (the `returnUrl` for MaintenanceApprovals, the Referer for Tickets) reopens the same tab.
- **Quotations:**
  - One card per work order at stage 4. All live quotations (Nominated + Collected) sit side by side.
  - The nominated one is marked «المرشَّح», the cheapest «الأرخص».
  - Each shows the supplier's SLA % and past jobs from `SupplierPerformanceAsync` over the last 12 months, plus the warranty text and the file.
  - Approve/Reject act on the nominated quotation only, as the system always worked. They post to `MaintenanceApprovals/Approve` and `/Reject`.
- **Invoices:** approved quotation total vs. invoice amount; variance % coloured (≤ 0 green, ≤ 10 amber, > 10 red); variance reason; before/after photos link (work order) and the file. Buttons → `ApproveInvoice` / `RejectInvoice`.
- **إغلاق:**
  - Uses `ClosureQueue.AwaitingClosure`, the shared rule moved out of `QualityDashboardService`: Resolved, plus stage 8 for work-order tickets. Limited to accessible branches.
  - Each item is labelled «صيانة · المرحلة 8» or «تذكرة عادية». It shows up to 4 photos, plus who confirmed receipt or who resolved it.
  - When `WorkOrderService.InvoicesAllowClosing` is false, «إغلاق» is disabled and the reason is shown.
  - Buttons → `Tickets/Approve` and `Tickets/Reopen`.
- **دفع:**
  - Lists `ApprovedUnpaidInvoices`, oldest approval first, each with «اعتمده: name · role».
  - «تعليم كمدفوعة» opens an inline confirm, then posts to `MarkPaid`. One invoice at a time; there is no bulk action.
- **Shared rules:**
  - Reject and Reopen open one modal where the reason is required. The submit button stays disabled until a reason is typed, and the server checks again.
  - Sort order: waiting > 24 h first, oldest first; then priority (عاجل → منخفضة); then oldest. Regular tickets get their priority from severity (`PriorityFromSeverity`).
  - Payments are highlighted after 7 days. Each tab shows 15 items, then a «+N» link to the full list page.
  - The double-action guard is unchanged: if QM already acted, Ops's post gets «تم اتخاذ القرار بالفعل — اعتمده/رفضه: …».

**QualityManager home:** in «يحتاج قرارك», the box (8 columns) replaces the «تذاكر بانتظار اعتمادك» card. «المهام المرسلة» and «زيارات اليوم» are stacked in the other 4 columns. This placement was chosen by the user. `DecisionsTotal` = inbox total + overdue sent tasks.

**Shared extractions (no behaviour change):**
- `Services/ClosureQueue.cs`, used by the QM service and the inbox.
- `Services/MyTasksQuery.cs`, now used by `MaintenanceHomeController.LoadMyTasksAsync` and the Ops home.
- `WorkOrderService.InvoicesAllowClosing(bool, statuses)` overload.
- The metrics service gains `AwaitingQuotations`, `AwaitingInvoices`, `ApprovedUnpaidInvoices`, `ApprovedUnpaidAsync`, `ApproverDecisionHoursAsync`, `MonthEndProjection`. `AwaitingOperationsAsync` now counts the first two.

**Files:**
- Services: `OperationsHomeService.cs`, `DecisionInboxService.cs`, `ClosureQueue.cs`, `MyTasksQuery.cs` (new); `MaintenanceMetricsService.cs`, `WorkOrderService.cs`, `QualityDashboardService.cs`.
- Models: `OperationsHomeViewModel.cs`, `DecisionInboxModels.cs` (new); `QualityManagerDashboardViewModel.cs`.
- Views: `Dashboard/OperationsHome.cshtml`, `Shared/_DecisionInbox.cshtml` (new); `Dashboard/_QualityManagerDashboard.cshtml`.
- `Controllers/DashboardController.cs`, `Controllers/MaintenanceHomeController.cs`, `Program.cs` (2 DI lines).
- `wwwroot/css/site.css` (`.dbx-*`), `Resources/SharedResource.en.resx` (+97 keys).
- `docs/design/operations-manager/home-mockup.html`.

**Build:** 0 warnings / 0 errors. **Not verified:** nothing was run (user's instruction — no app start, no database). In particular the EF translation of the new queries was not exercised: the nested quotation list per work order, the closing query, and the decision-time logs.

**Test checklist (for the user):**
1. Ops logs in → lands on «لوحة مدير التشغيل». The sidebar «لوحة القيادة» opens it too. CEO and MaintenanceManager homes are unchanged.
2. Empty database or a new month: every section renders with its empty text, ring «—», «لم تُحدد الميزانية», «تقدير» «—» in days 1–3.
3. Quotations tab: all live quotations of a work order are side by side, with «المرشَّح» and «الأرخص» correct. Approve → toast, the item leaves the list, you're back on the same tab. Reject without a reason → submit disabled. With a reason → stage 3.
4. QM approves a quotation from its home; Ops clicks Approve on the stale page → «تم اتخاذ القرار بالفعل — اعتمده: {QM} · مدير جودة».
5. Invoices tab: variance colours, reason, photo link. Approve and Reject (modal) both work.
6. إغلاق tab: a stage-8 work order with all invoices approved closes. One with a pending invoice shows «إغلاق» disabled with the reason. A regular Resolved ticket closes, and reopens with a reason.
7. دفع tab (Ops): «تعليم كمدفوعة» → inline confirm → «لأ» cancels, «أيوه، اتدفعت» marks paid. The QM home has no «دفع» tab, and a forged MarkPaid POST is refused.
8. Side cards: «مهامي» (assigned to me + overdue ones I sent), budget bar + estimate, «مستنية الدفع» link opens the «دفع» tab, alerts with working links.
9. «الفروع تحت المتابعة»: order follows the rule, each number opens its page.
10. QM home: the box sits in «يحتاج قرارك» (8 columns) with the two other cards beside it; the section badge = inbox total + overdue sent tasks; filters (range/city) still work.
11. English UI: all new labels are translated. Light and dark themes. Phone width (tabs scroll, quotations stack).

## 2026-10-08 — «فتح تذكرة» on the branch page (Dashboard/Branch) — NOT RUN

**Request:** on «مراقبة الفروع» → a branch, show «فتح تذكرة» next to «جدولة زيارة».

**Built:**
- `Views/Dashboard/Branch.cshtml`: the actions row (after «مهمة جديدة» / «جدولة زيارة») gets a «فتح تذكرة» link to `Tickets/Create?branchId={id}`. It shows only with `Policies.CreateTickets`, which means the QualityManager or OperationsManager on this page; the CEO doesn't see it.
- `BranchProfileViewModel.CanCreateTickets` is set in `DashboardController.Branch`.
- `TicketsController.Create` (GET) takes an optional `branchId` that preselects the «الفرع» picker, through the existing `BuildTicketCreateViewModelAsync(selectedBranchId)`. It applies only to roles that pick a branch; a BranchManager's own branch is never overridden.
- The POST is unchanged and still re-checks that the branch is active.
- resx: +1 key («فتح تذكرة» → "Open ticket").

**Build:** 0 errors. The only warnings are NuGet advisories (NU1902/NU1903) for `SixLabors.ImageSharp` 3.1.12, which appeared on today's restore; no code warnings. **Not run.**

**Check:**
1. As QM or Ops, open «مراقبة الفروع» → a branch → «فتح تذكرة». The form opens with that branch already selected; submit creates the ticket for it.
2. The CEO sees no button.
3. Opening `Tickets/Create?branchId=…` directly as a BranchManager still uses its own branch.

## 2026-10-09 — Group visits: one shared scored-results source

**Request (rule 4 of «زيارة مجمّعة»):** a completed group visit counts as ONE result (its combined score) in every dashboard, average, ranking and KPI; its parts' own audits must not count too; single audits count as before; groups not closed yet count nothing. One shared source, not a patch per query.

**Built:** `Application/Audits/ScoredResults` — `Of(context, supervisorId?)` returns `IQueryable<ScoredResult>` (`Id`, `IsGroup`, `BranchId`, `VisitDate`, `SubmittedAt`, `TotalScore`) = single audits (`Audits.Scored()` AND not a part of any group) UNION ALL closed groups with a score (`Completed`/`ClosedPartial`, not cancelled, `CombinedScore` not null; `VisitDate` = `ResultVisitDate`, `SubmittedAt` = `ClosedAt`). With `supervisorId`: their single audits + the closed groups in which they submitted a part (the group result counts once for each of its inspectors). Also `OfActiveBranches`, `LatestPerBranch(n)` (the old correlated "fewer than N newer" count) and `AuditIdsAsync` (result → its audits: itself, or a group's submitted scored parts — for drill-downs into `AuditCategoryScores` / `AuditAnswers`). `AuditRules.Scored()` is now only used inside it.

**Switched (every former `Audits.Scored()` aggregate):**
- `DashboardController.Index` company trend; `Branch` (last/previous score + trend + period average; «عرض آخر تقرير» opens the group page when the latest result is a group — `LastScoredVisitGroupId`; the «الزيارات المكتملة» KPI counts a group once via `OneEntryPerGroup`); `SupervisorHome` recent average (`Of(context, supervisorId)`).
- `BranchRowsQuery.LatestAuditsPerBranch` now returns `ScoredResults.LatestPerBranch` → branch table, BranchesOverview, Ops home branch list, QM branch table + sparklines, QM «أكبر تحسن» insight, QM heatmap (a group's cells = its scored parts' category scores), BranchHome rank. `BranchRow`/`OperationsBranchRow` gained `LastVisitGroupId`; links go through `Services/ScoredResultLinks.For(url, auditId, groupId)`.
- `QualityDashboardService` compliance snapshots (`OfActiveBranches` in the CROSS APPLY query).
- `OperationsHomeService` month ring.
- `BranchHomeService` last 5 results: categories (`LoadCategoriesAsync` now takes the audit-id lists of the last/previous result) and recurring items (one dot per RESULT; a group's parts collapse into one dot).
- `AssessmentSuggestionService.WeakBranchesAsync` (latest results; failures counted per result).
- `AuditsController.Index` average (same filters on `ScoredResults`; the rows still list every audit, parts included).

**Unchanged on purpose (lists/counts of work, not scores):** recent-audit tables (Dashboard/Index, SupervisorHome «أحدث الزيارات», History, Audits/Index rows) still show every audit, parts included; SupervisorHome «زيارات الشهر» counts the supervisor's own submitted audits; QM «زيارات اليوم» lists each part with its own score; violation/answer counts (top violations, recurring failures) read real answers.

**Verified offline:** every query shape above translated with `ToQueryString()` (see `visits-audits.md` → "2026-10-09 — Group visits"). **Not verified:** app not run, migration not applied, numbers not compared against real data — smoke test step 4 in that section.


## 2026-10-13 — «لوحة المدير التنفيذي» (executive home, CEO) — smoke-tested on a DB copy

**Request:** `docs/design/ceo-dashboard/PROMPT.md` + the two images (`ceo-final-1-summary.png` «الملخص», `ceo-final-2-network-map.png` «خريطة الشبكة»; the numbers in them are samples). Only the executive view changes; no new policy/role/migration; read-only. The plan was approved by the user before any code. Decisions taken with the plan: the attention threshold = ScoreRating's High Risk band (**below 75**, not the prompt's 70) so colour and alert agree; the old `Index.cshtml` is **deleted**; alerts ordered red before amber.

**Route:** `DashboardController.Index(range, city, dtab, tab)`. QM → quality view, Ops → `OperationsHome` (unchanged); everyone else who passes `ViewExecutiveDashboard` (= the CEO today) → `View("ExecutiveHome", IExecutiveHomeService.BuildAsync(...))`. `tab = summary|map` (default summary), `range = week|month|quarter|year` (7/30/90/365 days, default month — `ExecutiveRanges`), `city` = optional (must be one of the active branches' cities, else ignored). Tabs and filters are plain links (server-rendered).

**Where every number comes from (one source each):**

| Number | Source |
|---|---|
| «المؤشر العام» (ring + aside), delta, 12-week trend | `Services/NetworkScoreSnapshots.AtAsync` — the QM compliance snapshot query moved out of `QualityDashboardService` unchanged (avg of each active branch's latest `ScoredResults` result before T; a closed group = one result). Delta = now − the snapshot at the period start («عن بداية الفترة»). Trend = snapshot at the end of each of the last 12 weeks (this week = now). |
| N ممتاز / متوسط / تحت | `BranchRowsQuery` `LastScore` → `ScoreRating.Of(score, 1)`: green (≥ `GreenFrom` 80) / Good (≥ `AmberFrom` 75) / High Risk. New public constants on `ScoreRating` (same values; `Of()` uses them) + `IsGreen` (now public) + `Tone` ("success"/"warning"/"danger"). |
| Subtitle «{company}: N فرعًا في M مدن · آخر تحديث» | `CompanyOptions.ResolveNameAsync` (new: CompanySettings → appsettings `Company:Name`; the assessment report PDF now calls it too); null → «شبكة الفروع». |
| Visits done / planned + sparkline | QM KPI rule (`NotCancelled`, ScheduledDate in the period ≤ today); sparkline = completed per 7-day bucket, last 8 weeks. |
| Open / overdue tickets | QM KPI rules (active branches; overdue = `Ticket.IsOverdue` written for SQL). No sparkline (would need the status history rebuilt per point). |
| Avg resolution days + change + sparkline | `Services/NetworkQueries.AverageResolutionDaysAsync` (moved from the QM service) / `AverageResolutionDaysPerWindowAsync` for the weekly sparkline. |
| Maintenance spend / budget / projection / running WOs / SLA % | `IMaintenanceMetricsService` only (`SpendAsync`, `MonthBudgetAsync`, `MonthEndProjection`, `OpenNowAsync`, `SlaComplianceAsync` over the period) on `IWorkOrderService.ScopedAsync()`; money via `MaintenanceText.Money`; no budget → «—». Only when the viewer holds `ViewMaintenance`, else «—». Network-wide even under a city filter (tooltip «على مستوى الشبكة»). |
| Best / weakest 5 | `BranchRowsQuery` rows, `LastScore` + `ScoreDelta`; never the same branch in both (best = up to 5 or half rounded up, weakest from the rest). Rows → `Dashboard/Branch/{id}`. |
| By city / map groups | Rows grouped by `City` (blank → «غير محدد», last on the map); average of scored rows; tiles worst first, no-score tiles last («—», neutral). |
| Map chips | «زيارة متأخرة» = `BranchesOverviewViewModel.IsLate` (> 30 days or never); «N تذاكر» from 3 open tickets. |
| «أكثر المخالفات تكرارًا» | `NetworkQueries.TopViolationsAsync` — the QM top-violations query moved out unchanged (+ optional branch filter): `!IsChecked` (YesNo «لا», Count > 0), `Template.IncludeInScoring`, VisitDate in the period; text via TextEn/Text. Not a new query (the prompt assumed one). |
| «المسؤول: …» | `ExecutiveHomeService.ResponsibleAsync`: active positions with a `PositionPermission` row for the key and ≥ 1 active holder, names joined « / »; none → line hidden. Keys: quality = `ViewQualityDashboard`, tickets = `ValidateTickets`, finance = `ManageMaintenanceFinance`. |

**«يحتاج انتباهك» (max 3, in this order):** (a) red — the worst branch in High Risk («هبط N نقطة» when it also dropped ≥ 5) + «و N فروع أخرى تحت 75%»; (b) red — high-severity overdue tickets: count + the most overdue one's days + branch; (a′) amber — the biggest drop ≥ 5 points among the other branches; (c) amber — `MonthEndProjection` above the month budget. Nothing → «لا يوجد ما يستدعي انتباهك الآن». Items about one branch link to its profile.

**Header:** `_HomeHeader` gained `HomeHeaderVariant.Wide` (greeting card alone, full width, bigger ring) + `HomeHeaderModel.Aside` (block on the end side, here «المؤشر العام» + delta pill); the KPI wrapper is skipped when `Stats` is empty. BranchHome / Ops / Maintenance headers unchanged.

**Sidebar:** `NavItemDef.AlsoAnyOf` (new) — «مراقبة الفروع» requires ViewExecutiveDashboard AND one of ViewQualityDashboard / ViewOperationsDashboard. The route `Dashboard/BranchesOverview` is unchanged. «لوحة القيادة» stays lit on both tabs (same action).

**Chart:** Chart.js 4.4.4, `cubicInterpolationMode: 'monotone'` (no overshoot), newest week on the start side (x reversed in LTR), dashed gold target line from `Dashboard:ComplianceTarget` (default 85, so it always shows), redraws on `raqib:themechange`. Sparklines + the spend ring are inline SVG (mirrored in LTR).

**Not built (follow-ups):** the «تصدير PDF» button; «٪ في موعدها» for visits (a visit can only be submitted on its own day — rule 7 — so it would always read 100%; «X% من الخطة» is shown instead); the design's «٣ زيارات متتالية تحت ٧٠٪ — أكثر المخالفات: …» sub-line (replaced by «آخر تقييم X% (كان Y%)»); an open-tickets sparkline.

**Files:** new `Services/ExecutiveHomeService.cs`, `Services/NetworkScoreSnapshots.cs`, `Services/NetworkQueries.cs`, `Models/ExecutiveHomeViewModel.cs`, `Views/Dashboard/ExecutiveHome.cshtml`, `_ExecSummary.cshtml`, `_ExecMap.cshtml`. Changed: `Controllers/DashboardController.cs`, `Services/QualityDashboardService.cs` (calls the shared queries), `Services/CompanyOptions.cs`, `Services/AssessmentReportBuilder.cs`, `Services/ScoreRating.cs`, `Services/SidebarNavigation.cs`, `Models/HomeHeaderModel.cs`, `Views/Shared/_HomeHeader.cshtml`, `Models/DashboardViewModels.cs` (removed `DashboardViewModel`, `RecentAuditRow`), `Program.cs` (1 DI line), `wwwroot/css/site.css` (`.exh-*`, `.bh-hero--wide`, `.bh-greet-aside`), `Resources/SharedResource.en.resx` (+74). Deleted `Views/Dashboard/Index.cshtml`.

**Build:** 0 errors; 10 warnings = the existing SixLabors.ImageSharp NuGet advisories.

**Verified** (app on http://127.0.0.1:5199 against a throwaway copy of the local DB, dropped afterwards; a Supervisor on the copy was turned into a CEO with the seeded CEO position = ViewExecutiveDashboard + ViewMaintenance + ViewTickets):
- CEO login → lands on the executive home; both tabs and every range (+ a bogus range/city) return 200, no server errors.
- Numbers vs independent SQL: visits 4/14, open tickets 8, overdue 0 — match. «المؤشر العام» 95.3% over 4 branches = the QM compliance card on the same data.
- QM regression (a user on the copy given the QM position): the QM dashboard and `QualityPart?part=period` → 200; compliance still 95.3, same top violations; «مراقبة الفروع» still in the QM sidebar, hidden for the CEO.
- Edge cases set on the copy: a branch with no City → «غير محدد» group (last); a 62% branch → red tile + attention item (a) with «المسؤول: مدير الجودة»; an overdue high ticket → item (b) with «مدير التشغيل / مدير الجودة»; no maintenance budget → «—» / «لم تُحدد الميزانية». City filter (القاهرة) + year range work.
- Chrome: dark and light themes; at 390px (iframe) no horizontal scroll, KPI cards 2×2, map tiles 2 per row, the city menu stays on screen. English UI: all new labels translated (user data without English names stays Arabic).
- Bugs found and fixed during the test: the same branch in both best/weakest when scores tie; the trend line overshooting (smoothing); «فرع فرع التجمع» in alert (b); the city menu opening off-screen on phones.

**Not verified:** an empty database; a real CEO account on the real DB; the maintenance budget ring / projection alert with a real budget and spend (no budget or spend rows in the local data); late-visit chips (no branch > 30 days in the local data); a real touch device.
