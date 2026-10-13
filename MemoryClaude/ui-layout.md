# BranchAudit — UI theme, layout, sidebar/navigation, RTL fixes

> Moved verbatim from the root CLAUDE.md on 2026-09-26 (original: MemoryClaude/CLAUDE.backup.md). Sections keep their original order and dates; later dated sections in other MemoryClaude files may supersede them — see the index in CLAUDE.md.

## UI theme (2026-09-14)

`Views/Shared/_Layout.cshtml` and every view under `Views/` were restyled to a dark, Tailwind-based theme, adapted from a client-supplied HTML template ("KABO SOP" — an unrelated F&B audit dashboard demo, same domain shape as this app). Notes for future sessions:

- **Tailwind is loaded via CDN** (`cdn.tailwindcss.com`) directly in `_Layout.cshtml`, plus a small inline `tailwind.config` (dark mode + an `brand` emerald color scale, currently unused but kept for parity with the source template). **Lucide** icons are also loaded via CDN (`unpkg.com/lucide@latest`) and initialized in `wwwroot/js/site.js` on `DOMContentLoaded`. This is fine for now but is not production-grade (no build step, relies on two CDNs at runtime, no SRI/version pinning) — swap for a real Tailwind CLI/PostCSS build before shipping, per the original recommendation.
- **`wwwroot/css/site.css` was fully rewritten.** It no longer holds general component styles (the old `.card`/`.btn-primary`/`.notes-input`/etc. classes are gone) — those are now inline Tailwind utility classes in each view. The file only keeps what Tailwind's CDN runtime JIT can't generate on its own: scrollbar styling, and badge/score classes whose *names* are emitted from C# (`BranchRow.ScoreCssClass`, `AuditReportViewModel.ScoreCssClass` → `score-good`/`score-mid`/`score-bad`; `Tickets.cshtml`'s local `SeverityBadgeClass`/`StatusBadgeClass` `@functions` → `badge-high`/`badge-medium`/`badge-low`, `status-open`/`status-inprogress`/`status-closed`/`status-rejected`). Don't remove these classes from `site.css` even though Tailwind is in play — they're load-bearing.
- **`wwwroot/js/site.js` is new** — Lucide init, a `showToast()` helper (unused today; no controller sets the `data-toast-success`/`data-toast-error` body attributes it looks for), and a `#sidebar-toggle`/`#sidebar` mobile toggle hook that has no corresponding button in the markup yet (add one if a mobile hamburger is wanted later).
- **RTL is preserved** (`<html lang="ar" dir="rtl">`). The sidebar is the first child of the layout's flex row, which browsers place on the visual right under `dir="rtl"` automatically — don't add `flex-row-reverse` or hardcoded `left/right` positioning, and prefer Tailwind's logical-property utilities (`ps-`/`pe-`, `ms-`/`me-`, `border-s`/`border-e`, `start-`/`end-`, `text-start`/`text-end`) over `l/r` ones anywhere new markup is added.
- **No C#, routes, model binding, or anti-forgery tokens were touched** — every `asp-for`/`asp-controller`/`asp-action`/`asp-route-*`, every `Answers[i].*` field name in `CreateAudit.cshtml`, and every `[ValidateAntiForgeryToken]`-backed form still points at the same actions with the same parameter names as before. This was a view/CSS/JS-only pass.
- **Not build-verified**, same caveat as the rest of this doc — this session had neither NuGet access nor shell access on the dev machine, only file read/write. Run `dotnet build` and eyeball each page after pulling these changes; Tailwind's arbitrary-value/logical-property classes used here (`text-[10px]`, `ps-5`, `border-e`, `end-5`, etc.) need Tailwind ≥3.3, which the CDN's `latest` build should satisfy, but this wasn't confirmed against a running app.

## Layout: full-width main content + "Core Operational Workflow Cycle" (2026-09-14, later same day)

Follow-up after the user compared the running app against the original source template (`index.html`, the "KABO SOP" demo the whole theme was adapted from back in the first "UI theme" pass — see above) and asked for two layout fixes plus one missing component:

- **`Views/Shared/_Layout.cshtml`**: the `<main>` content wrapper was `<div class="max-w-6xl mx-auto space-y-6">`, capping every page's content at 1152px and centering it — on any screen wider than that, this left large empty margins on both sides, which is what was reported as "massive empty dark spaces." Changed to `<div class="w-full space-y-6">` so content stretches to fill `<main>` (which is itself `flex-1`, i.e. all remaining width next to the sidebar). This is a **shared-layout change, so it affects every page**, not just the Home dashboard — this was intentional (the ask was generic, "main container, cards, and data table"), and it's safe because every other page's own content already self-constrains where it needs to (e.g. `Login.cshtml`/`SelectBranch.cshtml` cards use their own `max-w-md`/`max-w-lg`; `Branches.cshtml`/`Supervisors.cshtml`/`Dashboard.cshtml` tables already use `w-full` internally and will now genuinely fill the wider space instead of being capped).
- **Sidebar**: audited but **not changed** — `<aside id="sidebar">` in `_Layout.cshtml` is already unconditionally full-height (parent chain is `body.h-full.flex.flex-col` → `header.shrink-0` → `div.flex.flex-1.overflow-hidden` → `aside.shrink-0` + `main.flex-1`), and only hidden when `User.Identity.IsAuthenticated` is false. If it still doesn't appear in the browser after this pass: check whether the page was viewed logged out, and remember `dir="rtl"` places it on the **visual right**, not the left like the LTR reference template — that's an intentional carryover from the original UI theme pass, not a bug. Confirm on a real render before assuming it's still broken.
- **New "دورة سير العمل التشغيلية" (Core Operational Workflow Cycle) component**, added to `Dashboard.cshtml` between the KPI card row and the branch table: 6 small cards (رصد/تحليل/تعيين/تنفيذ/تحقق/تعلّم — Detect/Analyze/Assign/Act/Verify/Learn), the 6th highlighted in emerald. This is static/informational (no view-model changes), but its subtitles were deliberately written to describe **BranchAudit's actual pipeline**, not copied from the unrelated demo template: e.g. step 6 ("تعلّم — تصعيد الخطورة يمنع التكرار") refers to the real severity-escalation logic in `SubmitAuditCommandHandler.CalculateSeverity` (1st occurrence → Low, 2nd → Medium, 3rd+ → High). The reference template's other decorative elements — "Foodics POS Synced," "Critical Unresolved Issues," "Recurring AI Pattern Violations," an "AI Operations Intelligence" nav item — were deliberately **not** added; none of them correspond to anything this app tracks, and the user had already asked (in the branch-table redesign, above) to drop fabricated metrics like POS status rather than invent fake data for them.
- **Not build-verified**, same caveat as the rest of this doc.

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

## Supervisors removed from sidebar (2026-09-19, later the same day)

**Requested as**: "remove supervisors from sidebar because it has no meaning" — after the same day's earlier changes (`SupervisorsController.EditBranches`/`UpdateBranches` removed, since `SupervisorBranch` is no longer enforced anywhere; department now auto-derived from role, not picked per-supervisor), the "المشرفون" (Supervisors) admin screen had degraded into a strict subset of what `Employees/Index` already shows (name, email, active toggle) filtered to the Supervisor role — nothing on it was still doing unique work.

- **Only the sidebar nav link was removed** (`Views/Shared/_Layout.cshtml`) — explicitly, per the request's literal scope, `SupervisorsController`, `Views/Supervisors/Index.cshtml`, and `Policies.ManageSupervisors` were all left in place, just unlinked. The route is still reachable by direct URL for anyone with the policy.
- **Flagged, not decided**: whether to delete the controller/view/policy outright now that nothing links to it — left as an open question for the user rather than guessed at, consistent with this app's established "ask before deleting a whole resource" pattern (vs. "delete outright" being the norm for a single dead *action* like `EditBranches`/`SetDepartment` above, where a decision had already been made in-session).
- **Build verified**: `dotnet build` — 0 warnings, 0 errors.

**Files changed**: `WebApi/Views/Shared/_Layout.cshtml`.

## Mobile off-canvas sidebar fix (2026-09-19, later the same day)

Root cause of the "overlapping labels": `<aside id="sidebar">` in `_Layout.cshtml` carries the utility `bg-[rgb(var(--rgb-surface)/60%)]` (60% opaque). Fine in the desktop flow, but on <768px it's a `position: fixed` panel, so the page's cards/text showed through and collided with the menu labels. Fix (all in the `@media (max-width: 767px)` block of `site.css`): `#sidebar { background-color: rgb(var(--rgb-surface)) }` (opaque, theme token; id specificity beats the utility, desktop unchanged); box-shadow only on `.sidebar-open` (a closed transform-hidden panel's shadow leaked ~30px onto the screen edge); `#sidebar-backdrop` now fades via opacity/visibility (was display toggle) at `rgb(var(--rgb-overlay) / 60%)`, z-index 35 (< sidebar 40, header 30 sits above since the scrim starts at top:4rem). `--rgb-overlay` in the light theme changed from slate-900 (`15 23 42`, tinted the page blue) to `0 0 0` — this also makes the ticket resolve/reject modal scrims neutral black in light mode. JS unchanged (backdrop click, Esc and nav-link click already close it). **Note:** the global `@media (prefers-reduced-motion: reduce) { transition: none !important }` rule disables the slide/fade for users with reduced motion — this dev PC has Windows animations off (`MinAnimate=0`), which browsers report as reduced motion, so the slide is instant there by design. Verified with headless Edge at 375×812 in both themes (computed styles + screenshots + tap-to-close).

## Fix: RTL alignment of "رقم البند" (Q012) cells (2026-09-21)

Bug I introduced with the question numbers: `dir="ltr"` was put on the `<td>` itself, which flips that cell's `text-align: start` to the *left* — so "Q004" sat ~29px left of its right-aligned header. **Rule: in this RTL layout never put `dir="ltr"` on a `<td>`/block container to keep Latin text in order; wrap only the Latin text in an inner `<span dir="ltr" class="inline-block">`.** Fixed in `_AuditReport.cshtml` (failed-items + photos tables) and `Questions/Index.cshtml`; cell also got `whitespace-nowrap`. Same class of bug fixed in the deduction cell (`-4.7 نقطة`: the Arabic unit was inside the LTR span, scrambling the order; now only the number is LTR). Verified with headless Edge at 1200px and 375px: header text-right == every cell text-right, all inside their cell boxes.

## Audit report page: mobile layout pass (2026-09-26)

**Requested as**: fix the report page (`Audits/Details`, `Audits/Report`) on phones only — desktop must stay pixel-identical. Final mobile order: sticky PDF action → header (title, subtitle, badge, small logo, spaced) → info card → score gauge → rest unchanged.

- **All CSS is inside the existing `@media (max-width: 767px)` block of `wwwroot/css/audit-report-design-b.css`**, plus one `@media (min-width: 768px) { .rb-mobile-bar { display:none !important } }` guard.
- **PDF button**: new `.rb-mobile-bar` in `_AuditReportDesignB.cshtml`, a sibling *before* `.report-b` (outside the report card), carrying the `hidden` attribute → not rendered on desktop and ignored by Tailwind's `space-y-*` (`:not([hidden])`), so desktop spacing can't shift. Mobile shows it via `.rb-mobile-bar[hidden] { display:flex }` (beats preflight's `[hidden]`), `position: sticky; top: -1rem` (compensates `<main>`'s `p-4`, so it sticks flush to the top of the scroll area) with `-1rem` side margins + `1rem` padding (edge-to-edge background, `--rgb-page` at 92% + blur), full-width green button. The in-card `.rb-toolbar` is `display:none` on mobile.
- **Header**: `.rb-hdr` no-wrap row; text block `flex:1; min-width:0`; logo 3.25rem in the top-left corner (RTL end). `padding-bottom:1rem; border-bottom:1px var(--rb-line)` + `.rb-hero { margin-top:1.25rem }` for separation.
- **Card order**: `.rb-meta { order:-1 }` (info first, gauge second).
- **Also fixed (found while testing, mobile only)**: (a) the manager's email is one unbreakable token that made `.rb-meta` wider than the report, and the column flex stretched the gauge card too — both overflowed the report's left edge by ~30px → `.rb-meta { min-width:0 }` + `.rb-meta .v { overflow-wrap:anywhere }`; (b) the desktop `flex: 1 1 16rem` on `.rb-meta` became a 16rem *min height* once stacked (big empty padding) → `flex-basis:auto` on mobile.
- **Verified** (headless Edge, audit 14, QM): at 375px the measured top-to-bottom order is breadcrumb (80) → mobile bar (108) → title/logo (204, same row; logo at x=33, 52px) → info card (337) → gauge (557) → KPIs (875); no horizontal scroll; while scrolled the bar sits at the scroll area's top (barTop = mainTop = 64). **Desktop**: full-page screenshots at 1280 and 800 (viewport 6000px tall so nothing scrolls) before vs after: 0 differing pixels outside the evidence photo at 1280, 1 pixel off by 1 color unit at 800; the photo itself differs by the same amount between two runs of *identical* code (image decode noise), so desktop is unchanged. `dotnet build` 0/0. `Audits/Report` (supervisor) uses the same partial but wasn't opened (no supervisor password in the dev seed).

### Follow-up: mobile PDF button no longer sticky (2026-09-26, later)

User request ("لما اعمل سكرول لفوق زرار تحميل ميكنش ثابت"): `.rb-mobile-bar` is now a plain block above the report card (`justify-content:flex-end; margin:0.75rem 0 -0.5rem`) — `position:sticky`, the `top:-1rem` offset, the edge-to-edge negative margins, background and blur were removed. It still replaces the in-card toolbar under 768px and is still `hidden` on desktop. Verified at 375px: after scrolling `<main>` by 900px the bar is at −792px (scrolled away). Desktop re-diffed against the original baseline: 0 px (1280) / 1 px off by 1 (800) outside the photo.

## Cache-busting for site.css / site.js (2026-09-26)

User report: "قائمة النوتيفيكيشن مش بتفتح". The bell worked in a clean browser against the user's own running app (verified: opens on click, no JS errors), so the cause was the browser still using a cached **old site.js** (before the `[data-dropdown]` helper existed) — the assets were referenced without a version. Fix: `asp-append-version="true"` on `~/css/site.css` and `~/js/site.js` in `_Layout.cshtml`, and on `~/css/audit-report-design-b.css` in `Audits/Report.cshtml` + `Details.cshtml` (rendered as `?v=<content hash>`, changes whenever the file changes). **Rule: any new local CSS/JS reference must carry `asp-append-version="true"`.**

## Localization (Arabic + English) — phase 1 (2026-09-27)

**Request:** "عايز اعمل localization". Answers given: Arabic + English; start with the infrastructure plus a first phase (layout/sidebar/login); user-entered data should be bilingual too (separate English columns).

**What was built**
- **How it works:** `Localization/UiLanguage.cs` middleware (`app.UseUiLanguage()`, right after `UseStaticFiles`) reads the `.BranchAudit.UiLang` cookie (`ar` default / `en`) and sets **only `CurrentUICulture`**. `CurrentCulture` (number/date formatting and decimal model binding) is deliberately left unchanged, because switching it to `ar` would change the decimal separator and calendar. That is why this is a small custom middleware and not `UseRequestLocalization`.
- **UI strings:** `IStringLocalizer<SharedResource>`, injected into every view as `L` (`_ViewImports`). **The Arabic text itself is the key**: `@L["الفروع"]`. Arabic needs no resource file. English lives in `Resources/SharedResource.en.resx`, and a missing key just shows the Arabic. In controllers, inject `IStringLocalizer<SharedResource>` (see `AccountController._l`). DataAnnotations `ErrorMessage` values are also keys (`AddDataAnnotationsLocalization` → SharedResource).
- **`<html lang dir>`** comes from `UiLanguage.Lang`/`Dir`. LTR works mostly automatically because the views already use logical utilities (`ps-/me-/start-/end-`). The mobile off-canvas sidebar got a `[dir="ltr"]` override in `site.css` so it slides in from the left.
- **Switch:** a header button (shows "EN"/"عربي") posts to `CultureController.Set` (anonymous, antiforgery, `Url.IsLocalUrl` guard on `returnUrl`).
- **Encoder:** `WebEncoderOptions` set to `UnicodeRanges.All`. Before this, every `@`-rendered Arabic string was emitted as `&#x...;` entities. It looked correct on screen but produced about 6x the bytes. HTML-special characters are still encoded.
- **Bilingual data:** nullable `NameEn` on Branch/AuditTemplate/AuditCategory/Department/TicketType and `TextEn` on AuditQuestion (migration `AddEnglishNames`, `sql/AddEnglishNames.sql`). Every create/edit form for them has an optional English field (`nameEn`/`textEn`, `dir="ltr"` on the input only). Display goes through `UiLanguage.Pick(ar, en)`, which is used so far only in the admin lists (Branches/Departments/Templates/Questions/EditQuestion).
- **Translated so far:** `_Layout` (header, role badge, full sidebar), `Account/Login`, `Account/AccessDenied`, login error and validation messages.

**Files:** `Localization/UiLanguage.cs`, `Localization/SharedResource.cs`, `Resources/SharedResource.en.resx`, `Controllers/CultureController.cs` (new); `Program.cs`, `Views/_ViewImports.cshtml`, `Views/Shared/_Layout.cshtml`, `Views/Account/*`, `AccountController.cs`, `Models/AccountViewModels.cs`, `wwwroot/css/site.css`; the 6 entities + configurations; Branches/Templates/Departments/Questions controllers, view models and views; migration + SQL.

**Build:** 0 warnings / 0 errors. **Verified (curl against the running app, local DB):** the migration applied at startup; the login page renders `lang="ar" dir="rtl"` by default; after `Culture/Set` it renders `lang="en" dir="ltr"` with English title/labels and English validation messages; an external `returnUrl` falls back to `/`; Arabic is output as plain text after the encoder fix.
**Not yet verified:** the signed-in pages in a real browser (LTR layout of the sidebar and tables); the admin forms saving English values (built, not submitted).

**Not done yet (next phases):** every other view (dashboards, tickets, visits, audits, tasks, admin screens' own labels), controller `ErrorMessages`/toasts, notification texts (stored as Arabic text in the DB when created), `site.js` strings, the audit report page + QuestPDF PDF (hard-coded Arabic + RTL layout), and using `Pick()` wherever branch/template/category/question names are displayed outside the admin lists.

## Localization — phase 2: all screens, C# messages, report + PDF (2026-09-27/28)

**Request:** "طب يالا كمل" (continue the localization after phase 1).

**What was built**
- **Views:** every view is wrapped with `@L[...]`, including the Audits report page. Mixed text uses format keys (`@L["القالب: {0}", Model.TemplateName]`). JS strings inside views use `@Json.Serialize(L["..."].Value)` (confirm dialogs, chart labels, preview labels). The language button's own "عربي" label stays literal on purpose.
- **C# text:** `Localization/UiText.cs` provides a static `UiText.T(key, args)`, initialized in `Program.cs` from the singleton `IStringLocalizer<SharedResource>`. It reads `CurrentUICulture` on every call. It's used for ErrorMessages, toasts, status/role/target labels (`EmployeeRow`, `TasksViewModels`), `TimeAgoText`, `MyWorkService`, `TaskConversationService`, `CompanyLogoService` errors, `AuditPdfData` labels and `AuditPdfService`. `AccountController` was switched from the injected `_l` to `UiText.T`.
- **Deliberately still Arabic:**
  - Stored text: notification messages in `NotificationService`, `VisitsController` and `TasksController`, and the "نفذ المهمة" comment body. Translating these at creation time would freeze the *sender's* language. A proper fix means storing key + args and translating at display time (needs a migration).
  - `RoleDepartmentMapping` department names, because departments are matched by name.
  - The admin-only `AuditsController.PdfDiagnostics` text.
- **Data names:** in EF projections, `(UiLanguage.IsEnglish && x.NameEn != null ? x.NameEn : x.Name)`. EF parameterizes the static property into a SQL `CASE`, so it's also safe in `GroupBy`/`OrderBy` (for example the ticket-type breakdown in `DashboardController`). In memory, `UiLanguage.Pick`. Covered: Audits, Dashboard, Tickets, Visits, Invoices, Tasks, MyWork, TaskConversation, Employees (branch/department dictionaries), dropdown options (branch/template/ticket type/department). Edit forms still load the Arabic `Name` into the field; the English one is its own field.
- **Report page:** `audit-report-design-b.css` has `[dir="ltr"] .report-b { direction: ltr; }`.
- **PDF:** `SetUpPage` uses `ContentFromLeftToRight()` + mirrored margins in English. The new `PdfDirection` class (end of `AuditPdfService.cs`) has `AlignStart/AlignEnd/PaddingStart/PaddingEnd/BorderEnd`. These keep **exactly** the previous physical calls for Arabic and mirror them for English (band + 26mm margin on the left, numbers pinned right).
- **`task-comments.js`:** a small `t` dictionary keyed on `document.documentElement.lang`.
- **Translations:** +682 English entries in `Resources/SharedResource.en.resx`. A newline inside a key is stored as `&#10;` in the `name` attribute (a raw newline would be normalized to a space).
- **Bugs found and fixed while doing this:**
  - The wrapping script dropped the space between a text node and the next tag (`تقرير رقم <bdi>`): 32 spots restored.
  - 19 C# comment lines inside view `@{}` blocks had been wrapped as `@L["// ..."]`: restored.

**Build:** 0 warnings / 0 errors.
**Verified (curl, local DB, seeded QualityManager):**
- 15 admin pages return 200 in both languages with the correct `dir`.
- On English pages the remaining Arabic is only user data without `NameEn`/`TextEn`, stored notifications, and the "عربي" button.
- `Audits/ExportPdf/14` returns a PDF in both languages (en 232 KB, ar 217 KB, no exceptions in the log).

**Not yet verified:**
- **English PDF layout:** no PDF renderer was available here. Check that the band is on the left and the numbers on the right. If QuestPDF turns out to mirror `AlignLeft/Right` itself under LTR, swap the branches in `PdfDirection`.
- **Supervisor / BranchManager pages** (no passwords for those accounts), the audit form, and live task comments in English.

## Sidebar redesign — same sidebar as the QM dashboard images, for every role (2026-09-29/30)

**Request:** "عايز نفس السايد بار اللي في صوره بالظبط ويكون على كله مش مدير الجوده بس" (the sidebar in `docs/design/qm-dashboard/qm-dashboard-*.png`, for all roles). Answers given: brand = «رقيب» like the image (sidebar + tab title; login page and PDF unchanged); «تقارير التدقيق» = a new page listing all reports; الإعداد shows الموظفون + الأقسام instead of the image's «المشرفون».

**What was built**
- **`_Layout.cshtml` restructured:** `<body>` is now a row: full-height `<aside id="sidebar" class="app-sidebar">` (248px) + `#app-shell` column (top bar + `<main>`). The ids `#sidebar`, `#sidebar-backdrop`, `#app-shell` and the `<header>` element are kept so the report print CSS and `site.js` keep working.
  - Sidebar: logo (eye icon, «رقيب», «منصة جودة الفروع») → nav → user card (initials avatar, full name, role; chevron opens an upward `[data-dropdown]` panel with the email + «تسجيل الخروج»). Dark green in both themes.
  - Nav is written with a Razor local function `Nav(controller, action, icon, text, active, badge, softBadge)` + `Section(text)`; one block per role, only links the role's policies allow:
    - QualityManager/Operations/Maintenance: لوحة القيادة, الفروع, الزيارات, تقارير التدقيق · المتابعة: التذاكر (red badge), المهام (soft badge), الفواتير · الإعداد: القوالب والأسئلة, الموظفون, الأقسام, الإعدادات (= Dashboard/Admin).
    - CEO / BranchManager: لوحة القيادة (Index / BranchHome) · المتابعة: التذاكر, المهام.
    - Supervisor: لوحة القيادة (SupervisorHome), زياراتي, تدقيقاتي السابقة · المتابعة: المهام.
    - SystemAdmin: المتابعة: المهام · الإعداد: الفروع, القوالب والأسئلة, الموظفون, الأقسام, الإعدادات.
  - Top bar: mobile hamburger + small logo (md:hidden), then language / theme / bell. The old header "Admin" button and name/role/logout are gone (moved to the sidebar). Signed-out pages keep the old header with the original «نظام زيارات الفروع» branding and no sidebar.
  - `<title>` suffix is now «رقيب» / "Raqeeb" on every page.
- **`Services/SidebarDataService`** (scoped, `@inject`ed in the layout, one call per request): full name, initials, role label, `OpenTickets` (open = not Closed/Rejected, `IBranchAccessService` branches, active branches only — same number as the QM dashboard KPI; null unless the caller passes `Policies.ViewTickets`) and `MyWork`.
- **`IMyWorkService.CountAsync`**: the "مهامي" count with the same three predicates as `GetItemsAsync`, counted in SQL, **without** the recurring-visit top-up (a write) so page loads stay read-only.
- **`AuditsController.Index` + `Views/Audits/Index.cshtml`** («تقارير التدقيق», `Policies.ViewAnyVisit`): every submitted audit, newest first, GET filters branch / supervisor / from / to, 25 per page, total + average of the filtered set; rows open `Audits/Details`. `AuditsIndexViewModel` + `AuditListRow` in `AuditsViewModels.cs`.
- **`site.css`:** tokens `--rgb-side`, `--rgb-side-2` (light + dark), `--rgb-side-ink/-mute/-accent/-badge/-badge-soft/-badge-soft-text`; classes `.app-sidebar .side-sec .side-nav(.on) .side-badge(.soft) .side-foot .side-avatar` (sizes from the mockup; the active bar flips with `[dir="ltr"]`). Mobile off-canvas block: the panel now starts at `top: 0` (full height, over the top bar), uses the sidebar color, and the backdrop covers the whole screen.
- 21 English entries (the `&` in "Templates &amp; questions" must stay escaped — a raw `&` breaks the resx).

**Files:** `Views/Shared/_Layout.cshtml`, `Services/SidebarDataService.cs` (new), `Services/MyWorkService.cs`, `Controllers/AuditsController.cs`, `Models/AuditsViewModels.cs`, `Views/Audits/Index.cshtml` (new), `Program.cs`, `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`. No entity/migration/policy change.

**Build:** 0 warnings / 0 errors (`--no-incremental`).

**Verified** (app on :5199, local DB, headless Chrome screenshots + curl):
- QualityManager light/dark/English(LTR)/390px mobile with the menu open — matches the images' sidebar (logo, groups, active bar, red ticket badge, user card).
- Temporary Supervisor / BranchManager / CEO / SystemAdmin / OperationsManager accounts: each sees only its own links and **every sidebar link returns 200**; `/Audits` redirects CEO, Supervisor, BranchManager and SystemAdmin to AccessDenied; the reports filter by branch matches SQL (4 of 18).
- User card dropdown opens; sign-out from it works; the login page has no sidebar.
- Temporary users deleted afterwards (user count back to 11, no notifications/tasks left behind).

**Not verified / known gaps:**
- The "المهام" badge was 0 for every test account (none had pending tasks/handled tickets), so the soft badge's look wasn't seen with a number — same markup as the red one.
- The image's top-bar search box and chat button were not built (no such features).
- BranchManager's ticket badge wasn't seen with a number (the temp BM had no branch).
- Company logo (`CompanySettings.LogoUrl`) is not used in the sidebar — the image's app logo is shown instead.

## Sidebar: "الإعداد" section removed (2026-09-30)

**Request:** "شيل سكشن الاعادادت من سايد بار". Answer chosen: remove the whole section, keep only the «الإعدادات» link.

**What changed (`_Layout.cshtml` only):**
- QualityManager/Operations/Maintenance: the «الإعداد» heading and its links (القوالب والأسئلة، الموظفون، الأقسام) are gone; «الإعدادات» (Dashboard/Admin) now sits under «الفواتير» in «المتابعة». Final order: لوحة القيادة، الفروع، الزيارات، تقارير التدقيق · المتابعة: التذاكر، المهام، الفواتير، الإعدادات.
- SystemAdmin: الفروع/القوالب والأسئلة/الموظفون/الأقسام links removed; sidebar = «الإعدادات» (its landing page) · المتابعة: المهام.
- Those screens are reached from the cards on Dashboard/Admin (checked: the hub links to Branches, Questions, Employees, Departments, Supervisors, Invoices). New helper `IsSettingsArea()` keeps «الإعدادات» highlighted on the hub and on Questions/Templates/Employees/Supervisors/Departments/CompanySettings (plus Branches for SystemAdmin, which has no «الفروع» link).

**Build:** 0 warnings / 0 errors. **Verified (QM, curl + screenshot):** only the «المتابعة» section remains; «الإعدادات» is the active link on Dashboard/Admin, Questions, Employees and Departments. **Not verified:** the SystemAdmin sidebar after this change (no test account this time — same markup pattern as before).

**Follow-up (2026-09-30, same day):** "شيل الفروع برده من سايد بار" — «الفروع» removed from the QualityManager/Operations/Maintenance sidebar too (SystemAdmin already had none). Branches is reached from the Dashboard/Admin cards (2 links there); `IsSettingsArea()` now includes `Branches`, so «الإعدادات» is the active link on Branches/*. Sidebar for those roles: لوحة القيادة، الزيارات، تقارير التدقيق · المتابعة: التذاكر، المهام، الفواتير، الإعدادات. Build 0/0; verified as QM (Branches/Index 200 with «الإعدادات» active).

## 2026-09-30 — Top bar (header) redesign

**Request:** modern RTL top bar per a design spec — light bg #F9FAFB + #E5E7EB bottom border, greeting on the start (right) side in Tajawal, "+ جدولة زيارة" (#059669) on the far left with the pill period tabs (اليوم/الأسبوع/30 يوم/الربع) next to it, utility icons (EN, theme, bell with red badge).

**What was built:**
- `_Layout.cshtml` header is now `.topbar` (flex-wrap, `min-h-16`). Two optional sections: `TopBarTitle` (after the mobile logo, shown md+) and `TopBarActions` (rendered last → far left in RTL, after a `.topbar-divider`; on < lg it becomes a full-width second row via `order-last w-full`). Utility icons use `.topbar-icon` (borderless, 36px). Tajawal loaded from Google Fonts, applied to `.topbar` only.
- `site.css`: tokens `--rgb-topbar` / `--rgb-topbar-border` (dark = slate-900/800, light = #F9FAFB/#E5E7EB) + `.topbar`, `.topbar-icon`, `.topbar-divider`, `.topbar-tabs`, `.topbar-tab(.on)`, `.topbar-primary`.
- QM dashboard (`_QualityManagerDashboard.cshtml`) fills both sections; its in-page header is now `md:hidden` (phones only). `_QmRangeFilter` restyled as `.topbar-tabs` — still `data-qm-part="range"`, the no-reload swap script finds it document-wide.
- NotificationBell button → `.topbar-icon`; badge ringed with `--rgb-topbar`.

**Files:** `Views/Shared/_Layout.cshtml`, `Views/Shared/Components/NotificationBell/Default.cshtml`, `Views/Dashboard/_QualityManagerDashboard.cshtml`, `Views/Dashboard/_QmRangeFilter.cshtml`, `wwwroot/css/site.css`.

**Build:** 0 warnings / 0 errors. **Not yet verified:** visual check in a browser (light/dark, RTL + English LTR, mobile two-row wrap, period-tab swap).

## 2026-09-30 — Collapsible sidebar (desktop)

**Request:** an arrow at the top of the sidebar that hides it; click again to show it.

**What was built:** `#sidebar-collapse` (chevrons, next to the logo, md+ only) adds `.sidebar-collapsed` on `<html>`; `#sidebar-expand` (top bar, start side, only visible md+ while collapsed) removes it. The sidebar slides out via `margin-inline-start: -248px` + `visibility: hidden` after the transition. State saved in `localStorage["sidebar"]` and re-applied by the head script before first paint (no flash). `.flip-ltr` mirrors the chevrons in English. Mobile off-canvas behaviour unchanged. New strings "إخفاء/إظهار القائمة الجانبية" added to `SharedResource.en.resx`.

**Files:** `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`, `Resources/SharedResource.en.resx`.

**Build:** 0 warnings / 0 errors. **Not yet verified:** in a browser (RTL + LTR, reload persistence, dashboard charts resizing).

## 2026-09-30 — Period filter + «جدولة زيارة» back in the page

**Request:** remove the filters and the new-visit button from the header and put them back below.

**What was built:** `_QualityManagerDashboard.cshtml` no longer defines `TopBarActions`; the range tabs + button are back in the page's own header row (end side, keeping the `.topbar-tabs`/`.topbar-primary` look). The greeting stays in the top bar (`TopBarTitle`; phones still get the in-page copy). `_Layout`'s `TopBarActions` section support is kept but currently unused.

**Build:** 0 errors. **Not yet verified:** in a browser.

## 2026-09-30 — Raqib app logo (docs/design/brand)

**Request:** replace the app logo with the new Raqib lockup (symbol + "RAQIB" + "رقيب" + tagline) in the platform colours, identical in Arabic and English, plus new favicons. Target: `docs/design/brand/raqib-logo-preview.png` (`raqib-logo-reference.png` is shape reference only — not used in the app).

**Where the logo lives now:**
- `Views/Shared/_RaqibSymbol.cshtml` (model `RaqibSymbolModel(Width, Class)`) — the symbol SVG inline (from `raqib-symbol.svg`, viewBox 8 0 80 64, height = width × 0.8). Gradient ids `raqib-wisp-{uid}` / `raqib-pupil-{uid}` get a per-render Guid suffix (sidebar + top bar render it twice per page).
- `Views/Shared/_RaqibLogo.cshtml` (model `RaqibLogoModel(Size = "sidebar"|"login", ShowText = true, Class)`) — the lockup, `dir="ltr"` internally, Arabic line `dir="rtl"`, tagline `dir=UiLanguage.Dir`. "RAQIB"/"رقيب" hard-coded (never localized); tagline = `@L["منصة جودة الفروع"]` (existing resx entry). `ShowText: false` → 44px symbol only with `title`/`aria-label` "رقيب RAQIB". Sizes: sidebar 74×59 / 21 / 20 / 11px, login 110×88 / 32 / 30 / 14px.
- Used in: `_Layout.cshtml` sidebar header (the collapse arrow is now `absolute top-0 end-0` so the lockup gets the full width); top bar `.topbar-brand` (symbol only — mobile always, md+ only while `.sidebar-collapsed`, rule in site.css); signed-out top bar (symbol only — replaced the old "ف / نظام زيارات الفروع" mark); `Views/Account/Login.cshtml` (login-size lockup above the card).
- Colours (`.raqib-logo*` in site.css): eye + "RAQIB" = `currentColor` (white in the sidebar, `--rgb-text-heading` elsewhere); "رقيب" = existing `--rgb-gold` (no new token); inside `.app-sidebar` (dark in both themes) `--raqib-gold` is pinned to the dark-theme gold 224 176 74. Wisps use the SVG's own gold gradient (#c8962a → #e0b04a), pupil the brand teal gradient, check white. Font: Tajawal.
- Assets: `wwwroot/img/brand/raqib-symbol.svg`, `raqib-app-icon.svg`, `raqib-symbol-1000.png`; `wwwroot/favicon.ico`, `favicon-32.png`, `apple-touch-icon.png` (no favicons existed before). `<head>` of `_Layout` links favicon.ico / app-icon SVG / apple-touch-icon with `asp-append-version`. Login uses `_Layout` (no separate layout).
- Not touched: company logo (`CompanySettingsController`), audit report page, `AuditPdfService`, page `<title>`.

**Files:** `Models/RaqibLogoModels.cs` (new), `Views/Shared/_RaqibLogo.cshtml` (new), `Views/Shared/_RaqibSymbol.cshtml` (new), `Views/Shared/_Layout.cshtml`, `Views/Account/Login.cshtml`, `wwwroot/css/site.css`, the assets above.

**Build:** 0 warnings / 0 errors. **Verified in Chrome (Debug build, localhost:5000):** sidebar AR dark, EN light (symbol 74×59, text doesn't wrap or overlap the arrow, unique gradient ids), collapsed sidebar (44×35 symbol + title), mobile header in a 390px iframe (dark + light), signed-out login (light + dark, 110×88 symbol), icon URLs return 200 with correct types. **Not verified:** the favicon as actually drawn in the browser tab strip, the mobile off-canvas sidebar opened, English login page, iOS home-screen icon.

## 2026-09-30 — Sidebar in the dark theme: navy instead of greenish-black

**Request:** the dark-mode sidebar (#070e0d) didn't match the slate/navy dark theme. Make it the cards/header colour with a 1px inner-edge separator, keep teal only for accents, same bg for the collapsed state and the mobile drawer, light mode unchanged, no new colours; shrink the sidebar logo ~15% and keep it clear of the » button.

**Where the sidebar colours live:** `site.css` tokens `--rgb-side` (bg), `--rgb-side-2` (hover / user card / user-dropdown border in `_Layout`), `--rgb-side-accent` (teal bar), `--rgb-side-ink/-mute/-badge*`; rules `.app-sidebar`, `.side-nav:hover/.on`, `.side-foot`, `.side-collapse:hover`, mobile `#sidebar` (under 768px). The light theme redefines `--rgb-side`/`--rgb-side-2` (11 31 27 / 18 48 42) — untouched.

**What changed:**
- Dark `:root`: `--rgb-side: var(--rgb-surface)` (#0f172a, same as cards/top bar), `--rgb-side-2: var(--rgb-surface-2)` (was 7 14 13 / 16 32 29). The mobile drawer and user card follow automatically. When collapsed, the desktop sidebar is hidden completely (nothing extra to style).
- Dark-only rules (`:root:not([data-theme="light"])`): `.app-sidebar` `border-inline-end: 1px solid rgb(var(--rgb-border))` (inner edge: left in RTL, right in LTR); `.side-nav.on` bg = `rgb(var(--rgb-side-accent) / 11%)` (the teal bar is unchanged); `.side-nav:hover svg` = `--rgb-side-accent`.
- Sidebar logo about 15% smaller: symbol 63px (`_RaqibLogo.cshtml`), RAQIB 18px, رقيب 17px, tagline 9.5px, gap 7px. The logo link got `pe-10`, so there is always ≥ 8px between the lockup and » (measured: 40px in Arabic).
- Left as they were: `--rgb-side-ink`/`--rgb-side-mute` (slightly green-grey text) and the soft teal count badge — these are text/accent colours, not backgrounds.

**Files:** `wwwroot/css/site.css`, `Views/Shared/_RaqibLogo.cshtml`, `Views/Shared/_Layout.cshtml`.

**Build:** 0 warnings / 0 errors. **Verified in Chrome (Debug, :5055, QM dashboard, Arabic):** computed sidebar bg rgb(15,23,42) = top bar, 1px rgb(30,41,59) left border, active rgba(47,211,179,.11); collapsed state; mobile drawer (390px iframe) bg rgb(15,23,42); light theme computed values unchanged (bg 11 31 27, active 18 48 42, no border). **Not verified:** English (LTR) dark sidebar border side, hover icon colour by actual mouse hover.

## 2026-10-01 — Home landing page (رقيب)

**Request:** replace the old Home/Index card ("نظام زيارات الفروع وضمان الجودة") with a standalone dark landing page (Phase-One hero), with "ابدأ الآن" / "دخول المنصة" routing anonymous users to Login and signed-in users to their role dashboard, reusing Login's exact per-role targets.

**What was built:**
- `Views/Home/Index.cshtml` — `Layout = null`; own `<head>` with Tailwind CDN + Lucide (same URLs as `_Layout`), Alexandria (Google Fonts) with Segoe UI/Tahoma fallback. Always dark (#1a1d1b + faint green radial glow), independent of the app theme toggle and `site.css` (not loaded). `viewport-fit=cover` + `env(safe-area-inset-*)` padding; `.landing-focus:focus-visible` gold outline. Header: `_RaqibSymbol` (same inline SVG `_RaqibLogo` uses, white eye via `currentColor`) + hard-coded "رقيب" (brand word, never localized — same rule as `_RaqibLogo`); language button posts to `CultureController.Set` exactly like the `_Layout` EN button (shows "English" in Arabic UI, "عربي" in English UI); green "دخول المنصة". Hero: pill badge, 2-line headline (white / gold #e9b95a), 3-line paragraph, gradient CTA "ابدأ الآن" with an arrow that points forward (arrow-left in RTL, arrow-right in LTR). `lang`/`dir` follow `UiLanguage`.
- `HomeController` — class-level `[AllowAnonymous]` (there's no global fallback policy, so it was already reachable; explicit now). New `Start()` GET: anonymous → `Account/Login`; signed in → `RoleLandingPage.For(User.IsInRole)`.
- `Services/RoleLandingPage.cs` (new) — the per-role landing mapping moved verbatim out of `AccountController.Login` (Supervisor → Dashboard/SupervisorHome, BranchManager → Dashboard/BranchHome, QM/Ops/Maint/CEO → Dashboard/Index, SystemAdmin → Dashboard/Admin, else Home/Index). Login now calls `RoleLandingPage.For(roles.Contains)`.
- `Resources/SharedResource.en.resx` — English for the 8 new strings.

**Files changed:** `Controllers/HomeController.cs`, `Controllers/AccountController.cs`, `Services/RoleLandingPage.cs` (new), `Views/Home/Index.cshtml`, `Resources/SharedResource.en.resx`.

**Build:** `dotnet build BranchAudit.sln` — 0 warnings, 0 errors.

**Verified (app on http://localhost:5000, curl + Chrome):** anonymous `/` → 200, landing renders (desktop screenshot matches the spec); anonymous `/Home/Start` → 302 Account/Login; QualityManager login → 302 /Dashboard, then `/Home/Start` → 302 /Dashboard → 200; language switch from the landing → English, `dir="ltr"`, arrow-right.

**Not yet verified:** BranchManager / Supervisor via `/Home/Start` (no seeded users for those roles — mapping is the same function Login uses); mobile-width rendering (browser window couldn't be resized); keyboard focus ring visually.

## 2026-10-02 — UI font: Cairo everywhere (+ light-mode readability)

**Request:** replace the thin, washed-out UI font (`body` = 'Segoe UI', Tahoma…, top bar = Tajawal) with one web font for the whole app. The landing page (Alexandria), the audit report/PDF (CairoAr) and the Raqib wordmark (Tajawal) stay as they are. **First done with IBM Plex Sans Arabic, then replaced the same day by Cairo:** Plex's Arabic looked disconnected. The final UI font is **Cairo**.

**What was built (final state)**
- **`_Layout.cshtml`:** one Google Fonts request, `Cairo:wght@400;500;600;700;800` + `Tajawal:wght@500;800` (the only two weights the logo uses), `display=swap`; the preconnects are kept. Tailwind CDN config:
  - `fontFamily.sans` = `Cairo, "Segoe UI", Tahoma, Arial, sans-serif` (same as body).
  - `fontFamily.mono` = `ui-monospace, Consolas, Cairo, monospace`: codes/dates stay monospace, and any Arabic in a `font-mono` cell falls through to Cairo instead of Segoe/Tahoma.
  - `fontWeight.black` → 700. `font-black` is used for headings, and the spec says headings are 700; the big numbers get 800 from site.css. `font-extrabold` keeps Tailwind's 800.
- **Name clash check:** the report's local files are the family `'CairoAr'` (`audit-report-design-b.css`), a different name from the Google `Cairo`, so the report and PDF are untouched.
- **`site.css`:**
  - `body` font = `'Cairo', 'Segoe UI', Tahoma, Arial, sans-serif`, `line-height: 1.6`.
  - `.topbar` no longer sets a font (inherits; was Tajawal). `.raqib-logo` keeps Tajawal.
  - `.badge-status` and `.score-badge` were `Consolas, monospace`. Consolas has no Arabic, so the status words («مفتوحة»…) really rendered in the system fallback. Both now `inherit`, and `.score-badge` 800 → 700.
  - Typography block after "Typography polish":
    - `input, button, select, textarea, optgroup { font-family: inherit }`.
    - Small text (`.text-xs`, `text-[9–12px]`, `small`) at 500 via `:where(...)` with zero specificity, so `font-*` utilities on the element win. A `:not(:where(.font-medium/semibold/bold/extrabold/black, b, strong, th, h1–h6) *)` guard keeps small text inside a heavier ancestor (e.g. `<thead class="font-semibold">`) inheriting that weight. `th` itself is left out on purpose: about 125 headers get their weight from thead/tr.
    - **Line-height 1.25** for `h1–h6` and `.text-2xl`, each `:not([class*="leading-"])`. That adds class-level specificity to beat Tailwind's own `text-*` line-height (Tailwind loads after site.css) and leaves explicit `leading-*` alone.
    - Only text-2xl among the number sizes gets the 1.25: Tailwind already sets 3xl+ at 1.2 or tighter. Forcing 1.25 on them made the QM KPI cards 6px and the compliance card 12px taller (measured), so it was removed.
    - Big numbers: `:is(.text-2xl … .text-6xl):is(.font-black, .font-extrabold)` → 800.
    - `td.font-mono { white-space: nowrap }`: with the wider web font, the English tickets table broke "2026-09-19" at the hyphen.
  - The `.bm-*` (branch monitor) 800/900 weights → 700.
  - **Light theme tokens:** `--rgb-text-muted` slate-500 → slate-600 (71 85 105) and `--rgb-text-faint` slate-400 → slate-500 (100 116 139). faint was ~2.6:1 on white yet carries real information in 150+ spots across 41 views (hints, dates, «منذ … يوم», empty states). Darkening the token fixes them all at once instead of reclassifying each spot, and muted moved too so it stays stronger than faint. `--rgb-text-subtle` (decoration) and the dark theme are unchanged.
- **Chart.js** (`Dashboard/Index`, `BranchHome`, `_QualityManagerDashboard`): right after the CDN script, `Chart.defaults.font.family = getComputedStyle(document.body).fontFamily` (CSS stays the single source; it followed the Plex → Cairo switch with no JS change), plus a redraw of every `Chart.instances` on `document.fonts.ready`, because a canvas drawn before the web font loads keeps the fallback glyphs.
- **Untouched:** `Views/Home/Index.cshtml` (Alexandria), `audit-report-design-b.css` / `AuditPdfService` / `Fonts/report` (CairoAr), the Raqib wordmark (Tajawal). Mono cells keep their monospace look.

**Files changed:** `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `Views/Dashboard/Index.cshtml`, `Views/Dashboard/BranchHome.cshtml`, `Views/Dashboard/_QualityManagerDashboard.cshtml`.

**Build status:** `dotnet build BranchAudit.sln`: 0 warnings / 0 errors (after both the Plex pass and the Cairo pass).

**Verified with Cairo** (app on :5199, local DB, QualityManager, Chrome):
- Script audit of every element with its own text, excluding the logo/report/svg: on Login, Dashboard (QM), BranchesOverview, Tickets, Tickets/Details, Visits calendar, Questions, Templates, Tasks, Tasks/Create and Audits/Details in Arabic, and on Tickets/Dashboard/BranchesOverview/Visits in English, every element computes to Cairo or the mono stack. Nothing computes to Segoe/Tahoma first.
- Cairo 400–700 load on every page, plus 800 where the big numbers use it (the browser downloads a weight only when it's used). Tajawal loads only 500/800. No text renders above 800.
- input/select/textarea → Cairo. `.raqib-ar` → Tajawal. `.report-b` → CairoAr. `Chart.defaults.font.family` → Cairo.
- **Heights vs the Plex build** (1400px iframe, same data):

  | | Plex | Cairo |
  |---|---|---|
  | QM KPI cards | 158/158/140/140 | identical |
  | Compliance card | 313 | 313 |
  | QM table rows | 64.8 | 64.8 |
  | Branch-monitor cards / KPIs | 308 / 108 | identical |
  | Ticket rows | 58.1 | 56.6 |
  | Visits rows | 57.9 | 57.9 |
  | Inputs | 41 | 41 |
  | `main` scroll heights: Dashboard / Tickets / Visits | 1778 / 1036 / 1453 | 1768 / 1012 / 1454 |

  Nothing got taller except Visits by 1px.
- 390px (English): Tickets, Dashboard, BranchesOverview, Visits have no horizontal overflow. No `yyyy-MM-dd` date wraps (checked by line rects) at 1400px or 390px.
- Screenshots: QM dashboard light (Arabic), QM dashboard dark (English).

**Not yet verified:**
- DevTools "Rendered Fonts" itself. The audit checks *computed* font-family plus loaded font faces; per-glyph fallback isn't directly observable from page JS.
- Heights against the original Segoe UI build: the baseline above is the Plex build, measured just before the switch.
- BranchHome/SupervisorHome under their own roles; the signed-out login page (only seen while signed in); a real phone; slow network (`display=swap` shows the fallback first).
- Whether the darker light-mode muted/faint feels too heavy anywhere.

## 2026-10-07 — Grouped, data-driven sidebar

**Request:** collapsible groups (لوحة القيادة · مراقبة الفروع · الزيارات ▾ · التقييمات ▾ · المتابعة ▾ · الصيانة ▾ · الإدارة ▾) for every role, one data-driven definition instead of per-role blocks, no route/policy change; accordion with remembered state, badge sums on collapsed groups, single-item groups as plain links, flyouts in the collapsed icon mode, mobile, RTL, both themes.

**What was built:**
- `Services/SidebarNavigation.cs` — `SidebarNavigation.Groups` (groups → `NavItemDef`: Arabic label key, Lucide icon, controller/action, `NavMatch` active rules, `Policy` and optional `Roles`, `SidebarBadge`, `SoftBadge`). `SidebarNavigationService.BuildAsync(user, controller, action, SidebarData)` keeps only items whose **page policy** the user passes (same policy the controller enforces), computes active state and badges, drops empty groups. Registered scoped in `Program.cs`.
- `Views/Shared/_SidebarNav.cshtml` — one group with one visible item = plain `.side-nav` link; otherwise `.side-group` (header `<button class="side-nav side-group-btn" aria-expanded aria-controls>` + chevron + `.side-group-badge` sum) and a `.side-group-panel` of `.side-sub` items (icon + label + badge). Inline script applies the remembered state (`localStorage["sidebar-groups"]`, try/catch) before first paint; the current page's group always opens.
- `_Layout.cshtml` — the per-role blocks and `IsFullAdmin/IsSettingsArea/Nav/Section/SubNav/IsAssessmentsArea` helpers are gone; it injects `ISidebarNavigationService` and renders the partial. Header/user card got `side-head`/`side-logo`/`side-user`/`side-label`/`side-user-panel` hooks for the rail.
- **Icon rail (behaviour change):** `#sidebar-collapse` now toggles `html.sidebar-collapsed` = a 72px rail (labels hidden, badges as corner bubbles, logo symbol only, toggle flipped) instead of hiding the sidebar (2026-09-30). In the rail a group header opens its panel as a `position: fixed` flyout next to the rail (site.js sets `--fly-top`); closes on outside click, Escape (focus back to the header), focus leaving it, resize. `#sidebar-expand`/top-bar logo no longer appear on desktop. Mobile (< 768px) always shows the full accordion in the off-canvas menu.
- `site.css`: `.side-tree`, `.side-group*` (grid 0fr→1fr expand, chevron rotation, badge only while collapsed, lit header for a collapsed active group), `.side-sub` restyled (icon, accent bar when active), rail + flyout block. `site.js`: group toggling/persistence, aria sync, rail toggle with swapped labels, flyouts.
- Strings: «الإدارة», «القائمة الرئيسية», «تصغير/توسيع القائمة الجانبية».

**Grouping per role** (verified from the server-rendered HTML for all 7 roles):
- QM: لوحة القيادة, مراقبة الفروع · الزيارات (الزيارات, تقارير التدقيق) · التقييمات (بنك الأسئلة, الامتحانات, النتائج) · المتابعة (التذاكر, المهام, الفواتير) · الصيانة (لوحة الصيانة, أوامر العمل, الفروع والأصول, فواتير الصيانة, التقارير, إعدادات الصيانة) · الإدارة (الإعدادات, الفروع, الموظفون, المشرفون, الأقسام, الأسئلة والقوالب, أنواع التذاكر).
- OperationsManager: as QM + «اعتماد الصيانة» in الصيانة.
- CEO: لوحة القيادة, مراقبة الفروع · المتابعة (التذاكر, المهام) · الصيانة (6 pages as QM).
- BranchManager: لوحة القيادة (BranchHome) · المتابعة (التذاكر, المهام) · «تقييماتي» (plain link).
- Supervisor: لوحة القيادة (SupervisorHome) · الزيارات (زياراتي, تدقيقاتي السابقة) · «المهام» (plain link).
- MaintenanceManager: «المهام» (plain link) · الصيانة (8 pages incl. الأصول والمعدات, الموردون والفنيون) — no «التذاكر» (see notifications-tasks.md 2026-10-07).
- SystemAdmin: «المهام» · الإدارة (7 pages). CompanySettings has no page of its own (its forms are on the hub), so it only lights «الإعدادات».
- Admin pages are back in the sidebar (removed 2026-09-30) because this request asked for «الإدارة».

**Duplicate invoices:** «الفواتير» (`InvoicesController`, ViewDashboard = QM/Ops, flat read-only list) and «فواتير الصيانة» (`MaintenanceInvoicesController`, ViewMaintenance, statuses/filters/approval) are different pages over the same `Invoices` table. QM/Ops/CEO see every invoice on «فواتير الصيانة»; the MaintenanceManager only work-order invoices. Both entries kept; pages not merged.

**Files:** `Services/SidebarNavigation.cs` (new), `Views/Shared/_SidebarNav.cshtml` (new), `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `wwwroot/js/site.js`, `Program.cs`, `Resources/SharedResource.en.resx`.

**Build:** 0 warnings / 0 errors (last full build before the temporary preview page; only a one-line CSS change since; not re-run after the preview page was deleted).

**Verified** (temporary `ZzSidebarPreview` page rendering the real partial with fake principals and fake counts; app run against an unreachable connection string `127.0.0.1,1` / `NoSuchDb_Preview`, so no database was touched; page and all temp files deleted, nothing committed):
- Per-role grouping and plain links for all 7 roles (HTML); badge sums (المتابعة 15 = 12 + 3, التقييمات 2); the active group starts open.
- Headless screenshots: QM expanded dark and light (with «الإدارة»/«الصيانة» open), QM rail dark and light, MaintenanceManager rail light. Fixed during the check: group headers were larger than plain links (`font: inherit` → `font-family: inherit`).
- Rail flyout opened by a click in a live tab: `position: fixed`, 232px, 80px from the edge, aligned with its header.

**Not verified:** the flyout visually (headless screenshots kept it closed — most likely the resize event headless Chrome fires, which closes flyouts by design); Branch Manager / MaintenanceManager mobile screenshots were taken but not reviewed; keyboard use (Tab/Enter/Escape); reload persistence of open groups in a real session; English (LTR); the user menu in the rail; the real `_Layout` with a signed-in user.

## 2026-10-07 (later) — Sidebar accordion + header badge sums

**Request:** (1) only one sidebar group open at a time: opening one closes the other (animated), clicking the open header closes it, on load the current page's group is open and the rest closed; on a page outside every group (e.g. لوحة القيادة) open the last group the user opened (localStorage, try/catch), otherwise none; replace the per-group remembered state with one "last opened group" value. (2) A closed group's header shows the sum of its items' badges (same badge style/position as the items), hidden while the group is open, updated on open/close without reload, nothing when 0; in the icon rail the sum shows on the group icon. Every role, RTL, both themes, no route/policy change.

**What was built:**
- Part 2 already existed from the morning's sidebar work (`SidebarNavGroup.BadgeSum`/`BadgeSoft`, `.side-group-badge` rendered only when > 0, hidden by CSS `.side-group-btn[aria-expanded="true"] .side-group-badge`; in the rail it is the absolute corner bubble of `.sidebar-collapsed .side-nav .side-badge`). Because hiding depends on `aria-expanded`, it updates on every toggle without reload. The header badge is red unless every counted item has a soft badge (then soft) — the same colour the items use.
- Fixed for the rail: the inline script now sets every header's `aria-expanded="false"` before first paint when the desktop rail is on. Before, the active group's header kept the server-rendered `"true"` until site.js ran, so its badge sum was hidden for a moment.
- `_SidebarNav.cshtml` inline script: the open group = the first group with `data-active="true"`, else `localStorage["sidebar-group"]` (a group key), else none. All other groups get `data-open="false"`. The old `localStorage["sidebar-groups"]` is removed. If the stored key isn't one of this role's groups, nothing opens.
- `site.js`: `saveGroups()` → `saveLastGroup(key)`. A header click (outside the rail) closes every other group and toggles this one; the existing grid 0fr→1fr transition animates both. Opening stores the key; **closing a group removes the key**, so "all closed" survives a visit to a page outside every group. Rail flyouts are unchanged and don't touch the stored key.
- Comments in `site.css` / partial updated.

**Files:** `Views/Shared/_SidebarNav.cshtml`, `wwwroot/js/site.js`, `wwwroot/css/site.css` (comment only).

**Build:** `dotnet build BranchAudit.sln` — 0 warnings / 0 errors.

**Not verified (the app was not run, per the request):** everything in the browser. That covers the accordion animation, load-time state on grouped and ungrouped pages, the last-opened restore, badge sums appearing and disappearing on toggle, the rail badge, mobile, LTR, and both themes.

## 2026-10-08 — Site-wide image lightbox / slider

**Request:** one shared lightbox for every image in the app (audit photos, ticket photos, work-order before/after, invoices, quotations, assessment images), opt-in by markup, RTL-correct, keyboard/touch/zoom, applied everywhere. No route/policy/data changes.

**What was built**
- `wwwroot/js/lightbox.js` (vanilla, no library, no new CDN) + `wwwroot/css/lightbox.css`. Loaded from `_Layout.cshtml` and `_ExamLayout.cshtml` through `Views/Shared/_LightboxScript.cshtml` (passes the localized labels as `data-text-*` on the `<script>` tag). `Home/Index` (Layout = null, landing page) does not load it.
- **Markup contract — every new page must use it for images:**
  - `<a href="FULL" data-lightbox data-lightbox-group="g" data-lightbox-caption="…"><img src="THUMB"></a>` — the viewer shows the link's href (full size); the thumbnail stays as is. Keep `target="_blank"` on the link: it is the no-JS fallback and is what a ctrl/middle click does.
  - `<img data-lightbox tabindex="0" role="button">` for a bare image (the src is shown; `data-lightbox-src` overrides).
  - Same `data-lightbox-group` value = one slider (document order). No group = single image. Group names must be unique per set on the page (e.g. `audit-q{Seq}`, `dbx-close-{ticketId}`).
  - Caption = `data-lightbox-caption`, else the thumbnail's `alt`.
  - Image detection: an `<img>` trigger is always an image; an `<a>` is an image only when its URL path ends in jpg/jpeg/jfif/png/gif/webp/bmp/avif/svg/heic/heif (uploads keep their original extension — `LocalFileStorageService`), or `data-lightbox-type="image"` (blob: previews). **Anything else (PDF invoices/quotes) is not intercepted** and is skipped from its group — so mixed "file" links can safely carry `data-lightbox`.
  - Delegated listeners on `document` → JS-rendered thumbnails work without re-init.
- **Behaviour:** fixed dark overlay (always dark — reads the same in both themes; focus rings use `--rgb-accent`); counter «2 / 5» (hidden, with the arrows, for one image); prev at inline-start / next at inline-end, chevrons mirrored in RTL; keys: Esc closes, ←/→ navigate (RTL: ← = next), +/− zoom, Tab trapped inside the dialog; the key handler is a **window capture listener that stops propagation while open**, so page handlers (the exam's Esc / Alt+arrows) don't fire. Backdrop tap/click or ✕ closes. Touch: swipe (RTL: swipe right = next), pinch-zoom, double-tap zoom, one-finger pan when zoomed, vertical swipe dismisses. Desktop: click toggles 2.5× at the cursor, wheel zooms around the cursor (1–5×), drag to pan when zoomed. Spinner while loading, red error box on failure (e.g. HEIC on a non-Safari browser) with «فتح الأصل» still available; neighbours are preloaded. `<html>`/`<body>` overflow locked while open; focus returns to the clicked thumbnail; `role="dialog" aria-modal="true"`, aria-labels on all buttons, `aria-live` counter.
- New resx keys (en): «عارض الصور», «الصورة السابقة», «الصورة التالية», «فتح الأصل», «تعذّر تحميل الصورة».

**Views changed → grouping**
| View | Images | Group |
|---|---|---|
| `Audits/_AuditReportDesignB` (Audits/Report + Details) | violation photos (thumb shown, original in viewer) | per failed question `audit-q{Seq}`; caption «Seq · question — supervisor note» |
| `Audits/Create` (JS strip) | selected-photo previews (blob:) | per question picker `audit-upload-{n}`; caption = file name |
| `Tickets/Details` | creation photos / resolution photos | `ticket-creation` (caption «صور عند الإنشاء · date») / `ticket-resolution` |
| `WorkOrders/Details` | before / after photos; quotation files; invoice files | `wo-before`, `wo-after`, `wo-quotes`, `wo-invoices` (PDFs untouched) |
| `Shared/_DecisionInbox` (Ops + QM homes) | closing photos; quote files; invoice file | `dbx-close-{ticketId}`, `dbx-quotes-{workOrderId}`, invoice single |
| `Invoices/Index` | invoice images | whole list `invoices`; caption «#ticket — type · branch · amount · date» |
| `MaintenanceInvoices/Index` | invoice files (📎) | whole list `maint-invoices` |
| `MaintenanceBranches/_InvoiceTable` | invoice files (📎) | `maint-invoice-table` |
| `MaintenanceApprovals/Index` | quotation / invoice attachments | single each |
| `AssessmentResults/Grade`, `MyAssessments/Exam`, `Shared/_AssessmentResultBody`, `AssessmentQuestions/Editor` | question image | single |

**Left as is (deliberately):** brand logo/watermark previews in `Dashboard/Admin` (upload-widget previews, the watermark one is a page simulation), the report logo, the landing page, and the new-image preview inside the Editor's upload `<label>` (a click there must open the file picker).

**Files:** `wwwroot/js/lightbox.js`, `wwwroot/css/lightbox.css`, `Views/Shared/_LightboxScript.cshtml`, `_Layout`, `_ExamLayout`, the views in the table, `Resources/SharedResource.en.resx`.

**Build:** `dotnet build BranchAudit.sln` — 0 errors; 10 warnings, all the pre-existing NuGet advisories for SixLabors.ImageSharp 3.1.12 (none from code). `node --check lightbox.js` OK.

**Not verified (the app was not run, per the request):** everything in the browser — open/close, groups, swipe/pinch on a real phone, zoom/pan, RTL arrow/swipe direction, PDF links still opening in a new tab, focus return, both themes, English UI.


## 2026-10-09 — `<main>` is now `relative` (layout "cut in half" fix)

**Request:** on `Employees/Create` the whole app (sidebar + content) showed only the top ~380px, with blank page below.

**Cause:** `<legend class="sr-only">` (and unpositioned `sr-only` radios) are `position:absolute`. With no positioned ancestor inside `<main>`, their containing block was `#app-shell`, so they sat outside the scroller, made the document taller than the viewport, and the *window* scrolled. Same root cause as `AssessmentResults/Grade` (2026-10-03, fixed there per element).

**Fix:** `_Layout.cshtml` → `<main class="relative flex-1 overflow-y-auto …">`. Every page is now protected; no per-element `relative` needed. Rule: absolutely positioned helpers inside page content are contained by `<main>`.

**Files:** `Views/Shared/_Layout.cshtml`. **Build:** not run (view-only change). **Not verified:** not reloaded in a browser; any page that relied on an absolute element positioning against `#app-shell` (none known) would now position against `<main>`.

## 2026-10-10 — Sidebar: «الأسئلة والقوالب» is its own last group

**Request / built:** in `Services/SidebarNavigation.cs` the item `admin-questions` («الأسئلة والقوالب», `Questions/Index`, matches Questions + Templates, `ManageTemplates`) left the «الإدارة» group and is now the only item of a new last group `templates` (label «الأسئلة والقوالب», icon `list-tree`), after «الإدارة». Same policy, match rule and resx key («Questions & templates»). One-item groups render as a plain link (`_SidebarNav` `IsSingle`), the same markup in the 72px icon rail (icon + `title`) and the mobile drawer. Groups with no visible items are dropped (`SidebarNavigationService`). With the seeded positions QM and Ops still hold `ViewAdminHub`, so for them «الإدارة» keeps one item and renders as a plain «الإعدادات» link, with «الأسئلة والقوالب» as a plain link below it; a position without `ViewAdminHub` gets no «الإدارة» entry at all. Per-role grouping above: unchanged except for this move. Dashboard/Admin hub untouched. No policy/route changes.
**Build:** 0 errors; 5 warnings = the existing SixLabors.ImageSharp NuGet advisories (no compiler warnings).
**Not verified:** app not run — the rail, mobile drawer and the QM sidebar weren't looked at in a browser.


## 2026-10-12 — UI theme v2 «Raqib Espresso» (supersedes the green/navy theme and the 2026-10-04 greeting card)

**Request:** redesign to the "Raqib-Option2-Espresso" reference — warm coffee-house palette, espresso sidebar, navy accents, orange primary actions, light + dark with a toggle. Visual only (no logic/routes/fields). Plus a QM-dashboard polish pass the same day.

**Theme mechanics (changed):**
- Light is the default (`:root`); dark = **`html.dark`** (was: dark default + `html[data-theme="light"]`). All 55 old `[data-theme]` selectors became `:root:not(.dark)` / `:root.dark`.
- `Views/Shared/_ThemeHead.cshtml` (new, used by `_Layout` + `_ExamLayout`): before-paint script (localStorage **`raqib-theme`** = `dark|light`, else `prefers-color-scheme`), Tailwind CDN config (`darkMode:'class'`, semantic names `bg-page`, `bg-surface`, `text-muted`, `bg-accent`, `text-danger-text`… mapped to `rgb(var(--rgb-…) / <alpha-value>)`, `font-display` = Amiri), fonts (IBM Plex Sans Arabic 400–700 body, Amiri 700 headings, Tajawal only for the `_RaqibLogo` wordmark).
- `wwwroot/js/site.js` `#theme-toggle`: toggles `html.dark`, saves `raqib-theme`, swaps aria-label/title «الوضع الداكن»/«الوضع الفاتح», dispatches the `document` event **`raqib:themechange`**. Chart pages redraw on it (`Dashboard/Index`, `Dashboard/Branch`, `MaintenanceReports`); the QM compliance chart observes `html`'s class.
- The existing `--rgb-*` names were kept (≈3,900 view usages) and re-valued; new tokens were added. Views keep `[rgb(var(--rgb-…))]` arbitrary values — they are tokens, so no view rewrite was needed. **Changing the palette later = edit the variables at the top of `site.css` only.**

**Tokens (top of site.css). Light (`:root`) / Dark (`.dark`):**

| Token | Light | Dark |
|---|---|---|
| `--rgb-page` | #F7F0E4 (+ orange radial glow .12, `--page-glow`) | #15100D (glow .10) |
| `--rgb-surface` (cards) | #FFFCF6 | #211712 |
| `--rgb-border` / `-strong` | rgba(43,29,20,.07/.14) pre-blended | rgba(244,230,193,.07/.14) pre-blended |
| `--card-shadow` | 0 2px 10px rgba(43,29,20,.05) | 0 2px 10px rgba(0,0,0,.25) |
| `--rgb-text-heading` / `-primary` | #2B1D14 | #F4E6C1 |
| `--rgb-text-muted` | #6E5A49 | #BBA98E |
| `--rgb-text-faint` (hints) | #76614F | #A38F74 |
| `--rgb-accent-600` (button fill) / `--rgb-accent` (hover) | #F28C28 / #F5A04C | same |
| `--rgb-on-accent` (text on orange/gold) | #2B1D14 | #2B1D14 |
| `--rgb-accent-text` (links) | **#A8530C** (spec #B45A0E failed, 4.2:1 on the page) | #F7A85A |
| `--rgb-gold` | #C9A96A | #C9A96A |
| `--rgb-navy` / `--rgb-h2` | #0D4B66 / #0D4B66 | #0D4B66 / #F4E6C1 |
| `--rgb-thead` (+ `-text`) | #E9F0F2 / navy | rgba(13,75,102,.35) blended / #F4E6C1 |
| `--rgb-initials-bg` / `-text` | #DCEAF0 / #0D4B66 | rgba(95,163,194,.18) blended / #8CC3DB |
| `--rgb-seg-on` (active segmented filter) | #0D4B66 + white | same |
| success bg / text / bar | #E3EEE7 / #3F6B52 / #5E8F73 | rgba(123,166,141,.16) / #9CC4AC / #7BA68D |
| warning bg / text / bar | #F3E6C6 / #7A5A1F / #C9A96A | rgba(201,169,106,.16) / #D8BC85 / #C9A96A |
| danger bg / text / bar | #F8E0DC / #A3302A / #C8392F | rgba(226,87,76,.15) / #F08A80 / #E2574C |
| `--rgb-danger-solid` (white-text buttons/counters) | #C8392F | #B8382E |
| `--danger-card-bg` / `-border` | #FBEAE6 / rgba(200,57,47,.18) | #3B1A18→#261411 / rgba(226,87,76,.28) |
| hero (greeting / QM compliance card) | #0D4B66→#082E40, text #F4E6C1, counts #F7A85A | same |
| delta pills on navy | ▼ #FFE1DA on rgba(226,87,76,.30) · ▲ #D6F0DF on rgba(123,166,141,.30) | same |
| sidebar `--side-bg` | #2B1D14→#1F150F | #1B130F→#140E0B |
| sidebar ink / label / hover | #E6D8BF / #B8A587 / rgba(244,230,193,.08) | same |
| sidebar active + counters | bg #C9A96A, text #2B1D14, bold | same |
| charts `--rgb-chart-1…6` | #F28C28 #0D4B66 #C9A96A #7BA68D #C8392F #8C6A3A | navy → #5FA3C2, red → #E2574C, brown → #B08A54 |

**Class mapping (site.css):** score-good / badge-low / status-resolved / visit-completed → success; score-mid / badge-medium / status-inprogress → warning; score-bad / badge-high / status-rejected / visit-missed → danger; status-open = accent outline; status-reopened = accent text on a light orange tint; status-closed / visit-upcoming = muted; visit-today = navy tint. Badges and status pills carry a leading dot (`::before`).

**Rules:**
- **Orange = primary actions only** («+ تذكرة جديدة», submit buttons, `.topbar-primary`), always with `--rgb-on-accent` text, never white. Never orange in the sidebar.
- The sidebar is espresso in both themes; the active item is gold. Logo = `wwwroot/images/raqib-logo-ondark.png` (cream wordmark, transparent) at full sidebar width + the tagline «منظومة التشغيل لقطاع الأغذية والضيافة» (`.side-brand` / `.side-tagline`); the collapsed rail shows the `_RaqibLogo` symbol (`.side-mark`). The login page shows the same image on an espresso panel (reuses the `.app-sidebar` class).
- Cards: solid surface, 22px radius, `--card-shadow`. A rule in site.css makes every `main .rounded-2xl` surface card solid — the views' translucent `/70%` classes are neutralised there. Section card = `.section-card` (24px) + `.section-title` (Amiri, 34×3 orange bar).
- KPI cards (`_KpiCard`): 40px icon chip on top, label, number; `KpiCardModel.Danger` = danger card + `.dot-danger`.
- Greeting card (`.bh-greet`, shared `_HomeHeader`): navy gradient, 24px, blurred orange glow (`::before`), Amiri heading, orange ring arc on a cream 12% track, `.bh-greet-btn` («راجعها الآن ←»: BranchHome only, when TodoTotal > 0, jumps to `#bh-todo`). **Supersedes the 2026-10-04 greeting-card standard.**
- Headings: `main h1`, `main h2/h3.font-black|bold`, `.bh-card-title`, `.font-display` → Amiri 700; small (text-sm) titles are bumped to 17px. An h2 written in the heading colour renders navy in light mode.
- Inputs: `:where()` defaults (surface bg, border-strong), orange focus ring; checkboxes/radios use an orange `accent-color`.

**QM dashboard (same day):**
- Compliance chart: y max 100, one point marker on the latest value, line #F7A85A (`--rgb-hero-accent`; the old `accent-text-hover` token turned dark brown on navy in light mode). The delta pill uses the light-on-tint pair above.
- The greeting uses `ApplicationUser.FullName` (it always did); the seeded QM is literally named "Quality Manager" (`DbSeeder`) — rename the account. It falls back to «مدير الجودة» only when the name is empty.
- «ملاحظات» card: `self-start` + a one-line empty state.
- **«يحتاج قرارك» badge = `DecisionInbox.Total` only** (`QualityManagerDashboardViewModel.DecisionsTotal`). It used to add `SentTasksOverdue`, so it read 4 while the tabs summed to 1. Overdue sent tasks now show as «{0} متأخرة» on the «المهام المرسلة» card. (User approved 2026-10-12.)
- Header: «X تذاكر عالية الخطورة» pill (`Model.OpenHigh`) when > 0; «+ تذكرة جديدة» is the orange primary action, «جدولة زيارة» the secondary one.
- «أداء الفروع»: 24px section card, initials avatar, 96×7 score bar + bold % + rating pill, and a client-side segmented filter (الكل / يحتاج متابعة = Good + High Risk / ممتاز = Excellent ≥ 90; rows with no audit only appear under الكل). The city filter is unchanged.
- `ScoreRating.TextCssClass` green → `--rgb-success-text` (was accent-text, which is orange now).

**Needs data (left out on purpose):** "▲ 3% vs last month" on the KPI cards that have no period delta (visits, overdue), KPI mini sparklines, a "N resolved" count on the greeting, and the "أخرى" folding beyond 8 categories (no chart has more than 8 slices; the old BranchHome Chart.js donut no longer exists — categories are bars).

**Not changed on purpose:** the `Home/Index` landing page (its own always-dark palette), the `Dashboard/Admin` PDF-watermark preview (mirrors the PDF's own colours), the audit report CSS/PDF (`audit-report-design-b.css` + `AuditPdfService` must stay in sync — out of scope), and the WhatsApp green on `.bm-call-wa`.

**Contrast (WCAG; normal text needs ≥ 4.5:1) — all pass:**

| Mode | Pair | Colors | Ratio | ≥4.5 |
|---|---|---|---|---|
| Light | Body text on page | #2B1D14 on #F7F0E4 | 14.39 | ✔ |
| Light | Body text on surface | #2B1D14 on #FFFCF6 | 15.91 | ✔ |
| Light | Muted on surface | #6E5A49 on #FFFCF6 | 6.37 | ✔ |
| Light | Muted on page | #6E5A49 on #F7F0E4 | 5.75 | ✔ |
| Light | Faint (hints) on surface | #76614F on #FFFCF6 | 5.71 | ✔ |
| Light | Faint (hints) on page | #76614F on #F7F0E4 | 5.16 | ✔ |
| Light | Accent text #A8530C on surface | #A8530C on #FFFCF6 | 5.25 | ✔ |
| Light | Accent text #A8530C on page | #A8530C on #F7F0E4 | 4.74 | ✔ |
| Light | Text on orange button | #2B1D14 on #F28C28 | 6.64 | ✔ |
| Light | Text on orange hover | #2B1D14 on #F5A04C | 7.77 | ✔ |
| Light | Text on gold | #2B1D14 on #C9A96A | 7.27 | ✔ |
| Light | Success badge | #3F6B52 on #E3EEE7 | 5.14 | ✔ |
| Light | Warning badge | #7A5A1F on #F3E6C6 | 5.12 | ✔ |
| Light | Danger badge | #A3302A on #F8E0DC | 5.54 | ✔ |
| Light | Danger text on danger KPI card | #A3302A on #FBEAE6 | 5.98 | ✔ |
| Light | Navy h2 on surface | #0D4B66 on #FFFCF6 | 9.26 | ✔ |
| Light | Navy on table header | #0D4B66 on #E9F0F2 | 8.22 | ✔ |
| Light | Muted on table header | #6E5A49 on #E9F0F2 | 5.65 | ✔ |
| Light | Initials avatar | #0D4B66 on #DCEAF0 | 7.71 | ✔ |
| Light | White on navy segmented filter | #FFFFFF on #0D4B66 | 9.48 | ✔ |
| Sidebar | Nav text on espresso (light mode) | #E6D8BF on #2B1D14 | 11.59 | ✔ |
| Sidebar | Section label on espresso (light mode) | #B8A587 on #2B1D14 | 6.81 | ✔ |
| Sidebar | Nav text on hover (light mode) | #E6D8BF on #3B2D22 | 9.43 | ✔ |
| Sidebar | Active item / badge text on gold | #2B1D14 on #C9A96A | 7.27 | ✔ |
| Sidebar | Nav text on espresso (dark mode) | #E6D8BF on #1B130F | 13.03 | ✔ |
| Sidebar | Section label on espresso (dark mode) | #B8A587 on #1B130F | 7.65 | ✔ |
| Greeting | Greeting text on navy (top) | #F4E6C1 on #0D4B66 | 7.64 | ✔ |
| Greeting | Greeting text on navy (bottom) | #F4E6C1 on #082E40 | 11.48 | ✔ |
| Greeting | Highlighted counts on navy | #F7A85A on #0D4B66 | 4.83 | ✔ |
| Greeting | Muted hero text on navy | #BFD0D6 on #0D4B66 | 5.96 | ✔ |
| Greeting | Text on «راجعها» chip | #F4E6C1 on #295E71 | 5.77 | ✔ |
| Dark | Body text on page | #F4E6C1 on #15100D | 15.23 | ✔ |
| Dark | Body text on surface | #F4E6C1 on #211712 | 14.16 | ✔ |
| Dark | Muted on surface | #BBA98E on #211712 | 7.67 | ✔ |
| Dark | Muted on page | #BBA98E on #15100D | 8.26 | ✔ |
| Dark | Faint (hints) on surface | #A38F74 on #211712 | 5.63 | ✔ |
| Dark | Accent text on surface | #F7A85A on #211712 | 8.95 | ✔ |
| Dark | Text on orange button | #2B1D14 on #F28C28 | 6.64 | ✔ |
| Dark | Success badge | #9CC4AC on #2F2E26 | 7.08 | ✔ |
| Dark | Warning badge | #D8BC85 on #3C2E20 | 7.14 | ✔ |
| Dark | Danger badge | #F08A80 on #3E211B | 6.02 | ✔ |
| Dark | Danger text on danger KPI card | #F08A80 on #3B1A18 | 6.42 | ✔ |
| Dark | Heading on table header | #F4E6C1 on #1A292F | 12.08 | ✔ |
| Dark | Muted on table header | #BBA98E on #1A292F | 6.55 | ✔ |
| Dark | Initials avatar | #8CC3DB on #2C3032 | 6.94 | ✔ |
| Light | White on solid danger button | #FFFFFF on #C8392F | 5.14 | ✔ |
| Dark | White on solid danger button | #FFFFFF on #B8382E | 5.76 | ✔ |
| Dark | White on navy filter | #FFFFFF on #0D4B66 | 9.48 | ✔ |
| Greeting | Delta ▼ #FFE1DA on red 30% (navy top) | #FFE1DA on #4D4F5E | 6.56 | ✔ |
| Greeting | Delta ▲ #D6F0DF on green 30% (navy top) | #D6F0DF on #2E6672 | 5.33 | ✔ |

**Build:** 0 errors; 10 warnings = the existing SixLabors.ImageSharp NuGet advisories.
**Not verified:** app not run — no page was looked at in a browser in either theme.

## 2026-10-12 — Login page logo = the new sidebar logo pair

**Request:** the login page still showed the old logo. **Cause:** the sidebar had moved to `wwwroot/images/raqeeb-logo-onlight.png` / `raqeeb-logo-ondark.png` (light/dark pair), but `Views/Account/Login.cshtml` still pointed at the old `raqib-logo-ondark.png`. **Fix:** Login uses the same two images on its `app-sidebar` panel inside a new `.login-brand` class (site.css): same light/dark swap as `.side-brand`. It's a separate class because `html.sidebar-collapsed` hides `.side-brand` / `.side-tagline`, and the tagline is forced visible inside `.login-brand`. `raqib-logo-ondark.png` is now referenced nowhere (file left in place). `SetPassword` / `LinkExpired` still use the `_RaqibLogo` partial (inline SVG), unchanged. The login tagline keeps its old text; the sidebar's newer «…الأغذية والمشروبات والضيافة» has no English in en.resx yet. **Not verified** in a browser.

## 2026-10-12 — Old Raqib symbol removed from the header

**Request:** «شيل اللوجو القديم من الهيدر». **Done:** `_Layout.cshtml` no longer renders `_RaqibLogo` in the top bar — neither the signed-in copy (shown on mobile and while the sidebar is collapsed, class `topbar-brand`) nor the signed-out one. The logo is now only the sidebar's (`raqeeb-logo-onlight/ondark.png` + the collapsed-rail `.side-mark` symbol, unchanged); `Account/SetPassword` / `LinkExpired` still use `_RaqibLogo` in their own page body. On phones the top bar now starts with the ☰ button. Build 0 errors. **Not verified** in a browser.

## 2026-10-13 — Invite / reset-password pages showed the old logo

- **Request:** a new user opening the «اعمل كلمة السر» link (on a phone) still saw the old Raqib logo.
- **Cause:** 2026-10-12 moved Login to the new `raqeeb-logo-onlight/ondark` panel, but `Account/SetPassword` and `Account/LinkExpired` still rendered `_RaqibLogo` (old symbol).
- **Built:** `Views/Shared/_LoginBrand.cshtml` = the Login logo panel (logo pair + tagline, `.login-brand`); used by Login, SetPassword and LinkExpired. `_RaqibLogo` is now only the collapsed-sidebar symbol (`.side-mark`, desktop) — and the landing page's inline SVG.
- **Still old:** `favicon.ico`, `apple-touch-icon.png`, `img/brand/raqib-app-icon.svg` (green eye icon, 2026-09-30) — the browser tab / phone home-screen icon. Not changed (needs new icon artwork).
- **Build:** 0 errors. **Not verified:** not opened in a browser.

## 2026-10-13 — Sidebar colour note + header «Wide» variant (executive home)

- **Sidebar colour (doc fix, no code change):** in light mode the sidebar is **cream** (`--side-bg: #FBF6EA`, a thin inner border `--side-border`, a dashed divider under the logo) with `raqeeb-logo-onlight.png`; espresso (`#1B130F → #140E0B`) only in dark mode with `raqeeb-logo-ondark.png`. The 2026-10-12 theme-v2 line "the sidebar is espresso in both themes" is stale (listed in `current-state.md`). Root `CLAUDE.md` fixed the same day.
- **`_HomeHeader` `Variant = Wide`** (`.bh-hero--wide`): the greeting card alone, full width, a 96/128px ring, a larger heading, plus `HomeHeaderModel.Aside` rendered as `.bh-greet-aside` (divider on the start side of the block; stacks under the text below 768px). The KPI wrapper is only rendered when `Stats` has items. Used by the executive home; the other homes are unchanged. Details: `dashboards.md` → "2026-10-13".
- **Executive home CSS** (`.exh-*`, end of `site.css`): tabs (orange underline on the active tab), city menu (`<details>`; opens towards the end on desktop, towards the start below 768px), KPI cards with inline-SVG sparklines (mirrored in LTR so the newest point is on the start side), attention items (`--tone-*` tokens), bars, map tiles (`--tone-bg/-border/-text` = the ScoreRating token family; neutral `.exh-tile--none`), legend dots. Tokens only, no raw hex.
