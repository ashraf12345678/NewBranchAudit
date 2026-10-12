# BranchAudit — Visits (audit entry point), scheduling/recurrence, AppClock timezone

> Moved verbatim from the root CLAUDE.md on 2026-09-26 (original: MemoryClaude/CLAUDE.backup.md). Sections keep their original order and dates; later dated sections in other MemoryClaude files may supersede them — see the index in CLAUDE.md.

## Visits/scheduling rework: no more SupervisorBranch restriction + recurring scheduled visits (2026-09-19, later same day)

**Requested as**: remove the `SupervisorBranch` restriction on who can visit which branch entirely (any active Supervisor can now audit any active Branch); replace the QualityManager-only flat "scheduled visits" admin list with a "الزيارات" tab showing one row per Supervisor and their next upcoming visit; support recurring visits (weekly/monthly), generated as real rows ~3 months ahead rather than stored as a rule; auto-mark a scheduled visit complete when a matching audit is submitted; give the Supervisor a "start audit" shortcut on their home page that's only enabled the exact scheduled day. Explicitly framed as replacing (not parallel to) the `ScheduledVisit` feature added earlier the same day (see "Ticket resolve/validate workflow" era entries above, and the `ScheduledVisit` bullet under "Current state at a glance" → Entities).

- **`SupervisorBranch` enforcement removed from both places that checked it**: `VisitsController.SelectBranch` now lists every active `Branch` (`_context.Branches.Where(b => b.IsActive)`), not a `SupervisorBranch`-filtered subset; `SubmitAuditCommandHandler` no longer throws `"أنت غير مصرح لك بعمل زيارة لهذا الفرع"` — that check block was deleted outright, not just relaxed. **Confirmed via grep**: neither file contains a functional `.SupervisorBranches` query anymore, only explanatory comments. The `SupervisorBranch` entity/table/config are untouched and still in the DB, per the request ("might need it later") — `IBranchAccessService.GetAccessibleBranchIdsAsync()`'s Supervisor case is the one remaining actual consumer, left as-is since it's out of this task's stated scope (and has no visible effect today — Supervisor doesn't hold `Policies.ViewTickets`, the main policy that scope feeds).
- **`SupervisorsController.EditBranches`/`UpdateBranches` removed outright** (not disabled) — a screen for editing a table nothing reads anymore would be actively misleading. `SupervisorBranchesViewModel`/`BranchAssignmentRow` and `Views/Supervisors/EditBranches.cshtml` deleted; `SupervisorRow.BranchNames` and the "الفروع"/"إدارة الفروع" column removed from `Views/Supervisors/Index.cshtml`; `SupervisorsController`'s now-unused `IApplicationDbContext` constructor dependency removed too (it had nothing left to query).
- **`ScheduledVisit` repurposed in place** (not a second parallel table) — `Status` (`ScheduledVisitStatus`: Scheduled/Done/Missed) replaced by `RecurrenceType` (`None`/`Weekly`/`Monthly`, new enum), `RecurrenceGroupId` (`Guid?`, links every occurrence generated from one recurring rule), and `IsCompleted` (bool). The entity/controller/table names were deliberately **kept** as `ScheduledVisit*` rather than renamed to `Visit` — the sidebar label changed to "الزيارات" instead, since a `Visit` entity would collide with the pre-existing "Visit = Audit" language already everywhere else in this app (`VisitsController`, `VisitRow`, "زياراتي السابقة", "أحدث الزيارات") — see `ScheduledVisitsController`'s own doc comment.
- **Recurrence generation**: new `Application/Common/Services/VisitRecurrenceGenerator.cs` — a pure, DB-free static helper (`GenerateOccurrences(afterDate, until, type)`) shared by every place that needs to generate occurrence dates, so the date-math exists exactly once. Confirmed the "~3 months upfront" approach makes sense as asked (small row counts — weekly ≈13 rows, monthly ≈3 — not overkill) rather than proposing an alternative.
- **Keeping recurring visits topped up — no background job exists anywhere in this app**, so this uses two complementary triggers instead of a scheduler:
  1. **Completion-triggered** (`SubmitAuditCommandHandler`, Application layer): when a submitted audit matches a `ScheduledVisit` (`SupervisorId`+`BranchId`+`ScheduledDate`), that visit's `IsCompleted` is set `true`; if it was the last (max-date) occurrence in its `RecurrenceGroupId`, the next ~3 months are generated immediately, in the same `SaveChangesAsync` call.
  2. **Lazy top-up on read** (new `WebApi/Services/IScheduledVisitService`/`ScheduledVisitService`, `TopUpRecurringVisitsAsync()`): called at the top of `DashboardController.SupervisorHome()` and `ScheduledVisitsController.Index()`/`Calendar()` — any recurrence group whose furthest generated date is within 30 days gets extended another ~3 months. This is what actually covers the "date passed without being completed" (missed) case from the request, since nothing else would ever notice that.
  This lazy-on-read design is offered as the "simpler alternative" the request invited — a real background job/cron was out of scope (nothing like it exists in this codebase) and would have been a much bigger addition. Tradeoff, stated plainly: a recurrence group nobody ever looks at (supervisor never logs in, admin never opens the Visits tab) won't top itself up. Accepted as reasonable given there's no scheduler to trigger it any other way.
- **`ScheduledVisitsController.Create`**: admin picks Supervisor (any) + Branch (any active) + date + recurrence; a one-time visit is a single row; a recurring one gets a fresh `Guid` `RecurrenceGroupId` and the first ~3 months of occurrences inserted in one `SaveChangesAsync`. `ScheduledVisitsController.Index()` now builds one row per Supervisor (soonest not-completed, today-or-later visit), not a flat list of every visit ever scheduled.
- **`Dashboard/SupervisorHome`**: new "زياراتك المجدولة القادمة" section (up to 5, soonest first) — each row's "ابدأ التدقيق" button is only an active link when `ScheduledDate == today`; any other day it renders as a disabled-looking, `title`-tooltipped label ("متاح يوم …") instead. The button links to `VisitsController.SelectBranch(branchId)` (gained an optional `branchId` query param, 2026-09-19, to preselect the branch — the template still has to be picked manually, since there's no "the one obvious template" concept). Two KPI tiles were also renamed/repurposed since they used to derive from `SupervisorBranch`: "الفروع الموكلة إليك" (`AssignedBranchesCount`) → "الفروع المتاحة للزيارة" (`ActiveBranchesCount`, = count of all active branches, since every one is now visitable); "متبقية اليوم" (`RemainingTodayCount`) → "زيارات مجدولة قادمة" (`UpcomingVisitsCount`, links to `ScheduledVisits/Calendar`). Both old fields would have been silently stale/wrong for any supervisor created after this change (nothing ever populates `SupervisorBranch` for them anymore).
- **Migration regenerated from scratch, not patched** — per the explicit instruction: `dotnet ef migrations remove` cleanly removed the original `AddScheduledVisits` migration (confirmed nothing had applied it to a real DB — this dev environment has no reachable SQL Server, `dotnet ef` failed to connect but that's expected and harmless for `migrations add`/`remove`, which only need design-time model creation via the pre-existing `ApplicationDbContextFactory`), then a fresh `AddVisitScheduling` migration was generated reflecting the final `ScheduledVisit` shape directly — a single clean `CreateTable` with `RecurrenceType`/`RecurrenceGroupId`/`IsCompleted` columns, no `Status` column, no leftover `ALTER TABLE` cruft from the old shape.
- **Build verified twice**: once right after all C#/Razor changes (0 warnings, 0 errors), once again after the migration regeneration (0 warnings, 0 errors).

**Files changed**: `Domain/Entities/ScheduledVisit.cs` (rewritten), `Domain/Enums/RecurrenceType.cs` (new), `Domain/Enums/ScheduledVisitStatus.cs` (deleted), `Infrastructure/Persistence/Configurations/ScheduledVisitConfiguration.cs`, `Infrastructure/Migrations/` (removed `AddScheduledVisits`, added `AddVisitScheduling`), `Application/Common/Services/VisitRecurrenceGenerator.cs` (new), `Application/Audits/Commands/SubmitAudit/SubmitAuditCommandHandler.cs`, `WebApi/Controllers/VisitsController.cs`, `WebApi/Models/VisitsViewModels.cs`, `WebApi/Views/Visits/SelectBranch.cshtml`, `WebApi/Controllers/SupervisorsController.cs`, `WebApi/Models/SupervisorsViewModels.cs`, `WebApi/Views/Supervisors/Index.cshtml`, `WebApi/Views/Supervisors/EditBranches.cshtml` (deleted), `WebApi/Controllers/ScheduledVisitsController.cs` (rewritten), `WebApi/Models/ScheduledVisitsViewModels.cs` (rewritten), `WebApi/Views/ScheduledVisits/Index.cshtml` (rewritten), `WebApi/Views/ScheduledVisits/Calendar.cshtml` (rewritten), `WebApi/Services/IScheduledVisitService.cs` (new), `WebApi/Services/ScheduledVisitService.cs` (new), `WebApi/Program.cs` (DI registration), `WebApi/Controllers/DashboardController.cs`, `WebApi/Models/DashboardViewModels.cs`, `WebApi/Views/Dashboard/SupervisorHome.cshtml`, `WebApi/Views/Shared/_Layout.cshtml` (sidebar label "جدولة الزيارات" → "الزيارات").

**Not yet done / flagged**: no smoke test against a running app with real data (build success + migration generation only). Before relying on this:
1. Apply the new `AddVisitScheduling` migration to a real dev DB (`dotnet ef database update`) and confirm it creates `ScheduledVisits` cleanly (no prior `AddScheduledVisits` migration ever having been applied means there's nothing to reconcile, but worth confirming on an actual database rather than just design-time model validation).
2. As QualityManager, schedule a Weekly recurring visit; confirm ~13 rows land in the DB immediately, all sharing one `RecurrenceGroupId`.
3. As that Supervisor, submit an audit for that branch on the scheduled date; confirm the matching `ScheduledVisit.IsCompleted` flips to `true` and, if it was the group's last occurrence, new rows appear.
4. Load `Dashboard/SupervisorHome` or `ScheduledVisits/Calendar` after manually backdating a recurring group's rows (or waiting) to confirm the lazy top-up in `ScheduledVisitService` actually extends a group whose furthest date has drifted inside the 30-day horizon.
5. Confirm a Supervisor can now audit a branch they were never linked to via `SupervisorBranch` at all — the core ask of this rework.

## Visit becomes the sole entry point of the audit process (2026-09-19, later the same day — supersedes the section above)

**Requested as**: the `ScheduledVisit`/`ScheduledVisitsController` feature above should not stay a side-tracking table — a Supervisor should no longer be able to freely pick any branch and start an audit at all. Instead, a QualityManager-tier admin assigns a Supervisor a specific Branch **and AuditTemplate** ("survey") for a specific date, and that assignment becomes the only door into the audit flow. Before touching code, the user was asked to confirm scope (naming: rename to `Visit` vs. keep `ScheduledVisit`; whether `TemplateId` should live on the entity) via `AskUserQuestion` — answered: rename to `Visit`, and yes, keep `TemplateId` on it (required, not optional).

- **Renames, to free up the literal name**: `ScheduledVisit` → `Visit`; old `VisitsController` (the audit-submission UI) → `AuditsController`; old `AuditsController` (the `/api/audits` JSON endpoint) → `AuditsApiController`; `ScheduledVisitsController` → `VisitsController` (now the admin's visit-scheduling screen). See the naming note at the top of the controllers table in "Current state at a glance" above — grep for the old names in any older part of this file and mentally substitute.
- **`SubmitAuditCommandHandler` now requires `VisitId`** (not `BranchId`/`TemplateId` picked freely) and re-validates independently of whatever the GET already checked: the visit belongs to the caller, isn't already completed, and its `ScheduledDate` is exactly `AppClock.Today` — same defense-in-depth pattern as everywhere else server-side validation exists in this codebase, not "trust the button was hidden."
- **`AuditsController.Create` GET removed `SelectBranch` entirely** — the only way in is a "ابدأ التدقيق" link from one of the Supervisor's own due Visits, on `VisitsController.Calendar` or the `Dashboard/SupervisorHome` preview. Both the branch and the template are locked to what the Visit specifies; the Supervisor picks nothing.
- **`VisitsController.Edit`/`Update`** (admin-side) — change date/branch/supervisor/template on a not-yet-completed Visit ("the supervisor can't make it that day"). Rejects editing a completed visit (one with an `AuditId`) with an error rather than silently allowing it, since editing branch/date afterward would desync the Visit from the Audit it already produced.
- **`VisitsController.Details`** (Supervisor-facing, new) — two sections: branch info + its manager's name/email (so the supervisor knows who to coordinate with on-site), and the visit itself with the same same-day-gated "ابدأ التدقيق" button `Calendar` already had (disabled/tooltipped on any other day).
- **Migration regenerated from scratch again**: the `AddVisitScheduling` migration from the section above was removed via `dotnet ef migrations remove` (never applied to a real DB) and replaced by `AddVisitAsAuditEntryPoint`, reflecting `Visit`'s final shape (`TemplateId` required, `AuditId` nullable FK) directly — same "regenerate, don't patch" convention as every other same-day migration churn in this file. SQL exported to `sql/AddVisitAsAuditEntryPoint.sql`.
- **Build verified**: `dotnet build` — 0 warnings, 0 errors.

**Files changed** (beyond the renames above): `Domain/Entities/Visit.cs`, `Infrastructure/Persistence/Configurations/VisitConfiguration.cs`, `Infrastructure/Migrations/` (removed `AddVisitScheduling`, added `AddVisitAsAuditEntryPoint`), `Application/Audits/Commands/SubmitAudit/SubmitAuditCommand.cs`/`SubmitAuditCommandHandler.cs`/`SubmitAuditCommandValidator.cs`, `WebApi/Controllers/VisitsController.cs` (rewritten as the admin screen), `WebApi/Controllers/AuditsController.cs` (rewritten as the audit-taking flow, renamed from the old `VisitsController.cs`), `WebApi/Controllers/AuditsApiController.cs` (renamed), `WebApi/Models/VisitsViewModels.cs`, `WebApi/Views/Visits/{Index,Create,Edit,Calendar,Details}.cshtml`, `WebApi/Views/Audits/{Create,History,Report,Details}.cshtml`, `WebApi/Views/Dashboard/SupervisorHome.cshtml`, `WebApi/Views/Shared/_Layout.cshtml` (sidebar link targets).

**Not yet done / flagged**: no smoke test against a running app (build success only). Before relying on this:
1. As QualityManager, create a Visit for a Supervisor with a specific Template; confirm it shows on that Supervisor's `Visits/Calendar` and that "ابدأ التدقيق" is disabled until the scheduled date.
2. On the scheduled date, confirm `AuditsController.Create` opens directly to that Visit's locked branch+template (no picker shown) and that submitting sets `Visit.IsCompleted`/`Visit.AuditId`.
3. Try POSTing directly to `AuditsController.Create` with a `visitId` belonging to another supervisor (should `Forbid()`), and with today's date not matching `ScheduledDate` (should redirect with an error) — confirm the server-side checks are real, not just UI-hidden.
4. Edit a completed Visit via `VisitsController.Edit` (should be rejected) and a not-yet-completed one (should succeed and the calendar should reflect the new date/branch/supervisor).

## Timezone bug fix: AppClock (2026-09-19, later the same day)

**Reported as**: "now i login as auditor and there is vist today and still closed !!" — a Visit scheduled for what the Supervisor considered "today" showed as locked/unavailable.

**Root cause, confirmed with concrete evidence, not assumed**: every "is this due today"/"is this overdue" check in the app computed "today" as `DateOnly.FromDateTime(DateTime.UtcNow)` or `DateTime.UtcNow.Date` directly. A `Visit.ScheduledDate`/`Ticket.DueDate` is a plain calendar date with no timezone attached, meant as "today" in the *business's* wall-clock terms — this app has no per-user/per-branch timezone setting anywhere to read instead. Whenever the business's real timezone (assumed Egypt/Africa/Cairo, UTC+2/+3) is ahead of UTC, local midnight arrives before UTC midnight — so for that daily gap, `UtcNow.Date` is still "yesterday" relative to the user's own calendar. Verified via `date -u` (showed real UTC was still 2026-09-18 while the reported "today" was already 2026-09-19) and a PowerShell check confirming `"Africa/Cairo"` fails to resolve on this dev machine but `"Egypt Standard Time"` resolves at UTC+3, numerically matching the symptom.

- **New `Domain/Common/AppClock.cs`** — `AppClock.Now`/`AppClock.Today`, resolving the business timezone via `TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo")` with a fallback chain (`"Egypt Standard Time"` → UTC) so this never throws even on a machine with no matching timezone entry.
- **10 call sites switched** from `DateTime.UtcNow`/`DateOnly.FromDateTime(DateTime.UtcNow)` to `AppClock.Now`/`AppClock.Today`: `Ticket.IsOverdue`, `TicketsViewModels.cs`'s duplicate `IsOverdue` (kept as a genuine duplicate, not a shared property, because it's inside a `.Select()` projection EF must translate to SQL — a shared computed property wouldn't translate), `SubmitAuditCommandHandler` (the visit-due-today check), `VisitsController.LoadIndexViewModelAsync`/`Calendar`, `AuditsController.Create`, `DashboardController.SupervisorHome`, and the `AppClock.Today`/`isToday` locals in `Views/Visits/Calendar.cshtml`/`Details.cshtml` and `Views/Dashboard/SupervisorHome.cshtml`.
- **`Views/_ViewImports.cshtml`** gained `@using BranchAudit.Domain.Common` so views can reference `AppClock` unqualified.
- **The Egypt-timezone assumption is explicitly flagged as unconfirmed**, not verified against an actual stated business location — if wrong, it's a one-constant fix (`AppClock.BusinessTimeZoneId`), not a re-audit of every call site, which is the whole point of centralizing this.
- **Build verified**: `dotnet build` — 0 warnings, 0 errors.

**Files changed**: `Domain/Common/AppClock.cs` (new), `Domain/Entities/Ticket.cs`, `Application/Audits/Commands/SubmitAudit/SubmitAuditCommandHandler.cs`, `WebApi/Controllers/VisitsController.cs`, `WebApi/Controllers/AuditsController.cs`, `WebApi/Controllers/DashboardController.cs`, `WebApi/Models/TicketsViewModels.cs`, `WebApi/Views/_ViewImports.cshtml`, `WebApi/Views/Visits/Calendar.cshtml`, `WebApi/Views/Visits/Details.cshtml`, `WebApi/Views/Dashboard/SupervisorHome.cshtml`.

**Not yet done / flagged**: confirm with the actual business stakeholders that Egypt/Cairo is the correct operating timezone — nothing in this codebase states it explicitly, it was inferred from the reported bug's timing and the app's Arabic-language UI.

## 2026-10-01 — Audit form: multiple photos per question + remove before submit

**Requested as**: on `Audits/Create`, let the supervisor attach several photos per question, remove any of them before submitting, and handle phone-sized uploads without a raw 413/500. Scoring, ticket generation, report/PDF layout and the photo rules ("Yes" + photo is forbidden, a negative answer on a `RequiresPhotoOnNegative` question needs a photo) stay unchanged.

**What was built**
- `AnswerInputModel.Photo` (single `IFormFile`) → `Photos` (`List<IFormFile>`). `AuditsController.Create` POST saves each non-empty file (at most `AuditUploadLimits.MaxPhotosPerQuestion` = 5, as a server-side guard) into `dto.PhotoUrls`. **No handler/DB/migration change** — `SubmitAuditAnswerDto.PhotoUrls`, `SubmitAuditCommandHandler` (one `AuditAnswerAttachment` per URL, rules use `PhotoUrls.Count`) and the report/PDF already handled lists.
- `Create.cshtml`: the real `<input type="file" name="Answers[i].Photos" accept="image/*" multiple>` is `sr-only` behind an "إضافة صورة" button (camera icon). No `capture` attribute, so phones offer both the camera and the gallery. Each question keeps its files in a JS array. On every add or remove the script rebuilds `input.files` with `DataTransfer`, so the plain multipart post sends exactly what's on screen, and a second pick adds to the selection instead of replacing it. You get a 64px thumbnail strip (`URL.createObjectURL`, revoked on remove), an "×" on each thumbnail (logical `end-0.5`), and a count ("صورة واحدة"/"صورتان"/"{0} صور"). Max 5: extra photos are ignored with an inline message and the button disables at 5. Non-image files are ignored with a message. Removing the last photo restores the initial state (strip/count hidden, `input.files` empty). Fallback for browsers without a `DataTransfer` constructor: the native input is shown instead.
- The submit-validation script reads each question's array (`picker.photoFiles()`; `hasPhoto = count > 0`), with the same two rules as before. It also blocks the submit when the photos' total size exceeds `MaxRequestBytes − 1 MB`, with an Arabic message.
- Failed-submit warning is now "لازم تضيف الصور تاني — الصور مش بتتحفظ لو الإرسال فشل". It appears for a negative answer on a required question (as before) **and** for any question that had photos in the failed POST (`existingAnswer.Photos.Count > 0`).
- **Request size**: the defaults were Kestrel `MaxRequestBodySize` ≈ 28.6 MB, `IISServerOptions.MaxRequestBodySize` ≈ 28.6 MB, IIS request filtering `maxAllowedContentLength` = 30,000,000 (returns IIS's own 404.13 page before the app sees the request), and `FormOptions.MultipartBodyLengthLimit` 128 MB per section (left alone because it's already above the new cap). The new audit-form-only limits:
  - `[RequestSizeLimit(AuditUploadLimits.MaxRequestBytes)]` = **100 MB** on `Create` POST only.
  - New `WebApi/web.config` with a `<location path="Audits/Create">` `requestLimits maxAllowedContentLength="157286400"` (150 MB, kept above the app's limit so the app's own friendly check answers first). The file **must** also keep its explicit `<location path=".">` aspNetCore block. Without it, `dotnet publish` merged the handler *into the Audits/Create location*, which would have broken every other URL. That was verified by publishing both variants and reading the output `web.config`.
  - New `WebApi/Filters/AuditUploadSizeGuardAttribute` (an `IAuthorizationFilter`, Order 500, so it runs before `RequestSizeLimit` 900 and antiforgery 1000). When `Content-Length` > 100 MB it saves a `ToastError` (explicit `TempData.Save()`, because short-circuiting skips the TempData filter) and redirects to `Create?visitId=…`. The form's action now carries `asp-route-visitId` so the filter can read the id without touching the body. Without the filter, an oversize body fails inside the antiforgery filter (400) or model binding (500).
  - The browser-side total-size check is the primary guard. The server redirect is answered before the body is uploaded, and a real browser that is still sending a large body sees a connection reset instead (observed with `fetch`, see below).
- Localization: 10 new keys in `SharedResource.en.resx`. The old "لازم ترفع الصورة تاني…" key was replaced.

**Files changed**: `WebApi/Models/AuditsViewModels.cs` (`Photos`, new `AuditUploadLimits`), `WebApi/Controllers/AuditsController.cs`, `WebApi/Views/Audits/Create.cshtml`, `WebApi/Filters/AuditUploadSizeGuardAttribute.cs` (new), `WebApi/web.config` (new), `WebApi/Resources/SharedResource.en.resx`.

**Build**: `dotnet build` 0 warnings / 0 errors. `dotnet publish -c Release` output `web.config` inspected: handler + aspNetCore in `location path="."`, request limit in `location path="Audits/Create"`.

**Verified** (app run against a throwaway restored copy `BranchAuditDb_SmokeTest`, since dropped; a known password was set on a supervisor in the copy only; test uploads deleted afterwards; Chrome on desktop):
- Two picks (2 photos, then 1) → 3 thumbnails, `input.files` = A,B,C, "3 صور". A real click on B's "×" → input and strip = A,C, "صورتان". Submit → report #27 has exactly 2 `AuditAnswerAttachments` and shows 2 thumbnails.
- 6 photos in one pick → 5 kept, max message shown, button disabled. A 7th photo and a `.txt` file are both ignored with a message. Removing all → strip/count/message hidden, `input.files` empty, button enabled. Then "Yes" + 1 photo → submit blocked with the yes-rule message. Required question answered "No" with every photo removed → blocked with the required-photo message.
- Server failure (Yes + photo sent with `form.submit()`, bypassing JS) → handler error shown, answers/notes kept, and the re-add warning shown on both questions that had photos.
- A fake 101 MB photo → client blocks the submit with the size message. A 40 MB PNG (above the old ~28.6 MB limit) → submits fine.
- curl with `Content-Length` 101 MB → `302 /Audits/Create?visitId=3` + TempData cookie, and the next GET renders the Arabic toast. A normal-size request is not intercepted. A `fetch` of a real 101 MB body from the browser got "Failed to fetch" (connection reset), as described above.

**Not verified**: phone-width layout and a real phone (camera capture via the picker, iOS Safari `DataTransfer`); the window resize didn't take effect during the test. Light theme not checked visually (it uses only existing `--rgb-*` tokens). Not checked on real IIS / the shared host: the `web.config` limit (the host may lock the `requestFiltering` section) and how the deployed `web.config` merges with any host-specific settings. Files saved during a *failed* submit stay on disk as orphans (pre-existing behaviour, now possibly up to 5 per question).

## 2026-10-01 — "تم التصحيح في الموقع" on the audit form

**Request:** let the supervisor mark a negative item as fixed on the spot; such an item must not open a ticket.

**What was built:**
- `AuditAnswer.CorrectedOnSite` (bool, `.HasDefaultValue(false)`) + `CorrectionNote` (max 500). Migration `AddAuditAnswerCorrectedOnSite` (two plain `AddColumn`s; SQL in `sql/AddAuditAnswerCorrectedOnSite.sql`).
- `Create.cshtml`: per question a "تم التصحيح فورًا" checkbox, visible and enabled only while the answer is negative ("لا" / count > 0); the "إيه اللي اتعمل؟" text box appears once it's ticked. Hidden fields are `disabled`, so they aren't posted. A failed submit re-renders both (checkbox state + note) from `Model.Answers`.
- Wiring: `AnswerInputModel` → `SubmitAuditAnswerDto` (`CorrectedOnSite`, `CorrectionNote`; validator caps the note at 500) → `SubmitAuditCommandHandler`. The handler stores them only inside `if (isNegative)`, so a positive answer ignores them, and the note is kept only when the box is ticked.
- **Rule:** `if (question.IsTicketTrigger && !answer.CorrectedOnSite)` → no ticket. Score deduction, `OccurrenceCount`, severity and photo rules are unchanged (a corrected item is still a negative answer, `IsChecked = false`).
- **OccurrenceCount check:** for both YesNo and Count it counts earlier `!IsChecked` answers to the same question at the same branch, +1. For Count, `IsChecked` is derived from count > 0, so it's correct for both. Verified 1 → 2 → 3 on three audits of one branch for a Count question.

**Files:** `Domain/Entities/AuditAnswer.cs`, `Infrastructure/.../AuditAnswerConfiguration.cs`, `Migrations/20261001144953_AddAuditAnswerCorrectedOnSite*`, `Application/.../SubmitAudit/{SubmitAuditAnswerDto,SubmitAuditCommandValidator,SubmitAuditCommandHandler}.cs`, `WebApi/Models/AuditsViewModels.cs`, `Controllers/AuditsController.cs`, `Views/Audits/Create.cshtml`, `Resources/SharedResource.en.resx`, `sql/AddAuditAnswerCorrectedOnSite.sql`. Report display: see `audit-report-pdf.md` (same date).

**Build:** 0 warnings / 0 errors; `has-pending-model-changes` → none.

**Verified** on a restored DB copy, by posting the real form: two ticket-trigger questions answered "No" + corrected → no ticket; one "No" not corrected → ticket; correction posted on a "Yes" answer → stored false/null; score 70.71 = 76.74 Yes/No base (corrected items still deducted) − 6.03 Count; failed submit (missing required photo) re-rendered the ticked box + note.

**Not verified:** the checkbox show/hide JS in a real browser click-through (markup and server-side initial state were checked; the JS was not exercised).

## 2026-10-01 — Visits page redesign (list + calendar) and visit deletion = soft cancel

**Request:** replace the per-supervisor table on `Visits/Index` with a list of individual visits (KPIs, status tabs, GET filters, paging, export, create modal), add a calendar view of the same page, and let admins delete a visit — in a way that survives the recurrence top-up.

**What was built**
- **Status = one rule.** `WebApi/Services/VisitQueries.cs`: `VisitStatus` (Completed/Today/Upcoming/Missed), written once as an expression `(isCompleted, date, today) → status` and used three ways: `StatusExpression(today)` (SQL CASE, for GroupBy tab counts), `WithStatus(status, today)` (SQL filter), `StatusOf(...)` (compiled, for rows in memory). Completed wins over the date; cancelled visits have no status (they are excluded first).
- **Page logic:** `Services/VisitListQuery` (same pattern as SentTasksQuery): filters → query, KPIs, tab counts, rows, calendar rows, CSV. `VisitsController.Index([FromQuery] VisitListFilter)` stays thin. Filters are GET (`q`, `supervisorId`, `branchId`, `templateId`, `period` 7/30/90/all — default 30 = last 30 days + all upcoming, `status`, `view`, `month`, `page`). `VisitListFilter.RouteValues(...)` builds every link, so the filters survive tabs/paging/toggle/export.
  - **Choices:** tab counts follow every filter incl. the period (list) or the month (calendar). KPIs follow search/supervisor/branch/template but **not** the period or the tab (each card has its own window): اليوم = Today status (sub-line = all of today's visits), تمت هذا الشهر = completed and scheduled this calendar month, قادمة (7 أيام) = upcoming ≤ today+7, فائتة = all missed. Search = supervisor FullName (ids resolved from AspNetUsers first) or branch Name/NameEn.
  - Rows newest first, 25 per page. النتيجة = Audit.TotalScore colored by the existing `ScoreRating` (2 decimals). Completed → "عرض التقرير" = **`Audits/Details`** (the admin view; `Audits/Report` is supervisor-own-only). Otherwise Edit + delete icons.
- **Calendar:** `?view=calendar&month=yyyy-MM`, partial `Views/Visits/_VisitsCalendar.cshtml`. Saturday first, RTL through `dir`, chips colored by `.visit-*` (site.css, light + dark; new tokens `--rgb-info`/`--rgb-info-text`). A chip opens the report or Edit. Side panel: "زيارات اليوم" + "تحتاج متابعة" (missed in the month). Below `md` a day list replaces the grid. `VisitsController.Calendar` (the supervisor's own) is unchanged except that it now hides cancelled visits.
- **Export:** `VisitsController.Export` — CSV of exactly the list's rows (all pages), UTF-8 with BOM, `الزيارات - {date}.csv` / `Visits - {date}.csv`.
- **Create modal:** `_VisitCreateModal.cshtml`, same POST `Visits/Create` and validation (plus a missing-date check). On error, Create re-renders Index (default filters) with the modal open, the posted values and the errors. It carries a `returnUrl`, so success goes back to the filtered list.
- **Delete = soft cancel.** `Visit.CancelledAt` / `CancelledByUserId` / `RecurrenceEndDate` (migration `AddVisitCancellation`). All rules live in **`Application/Visits/Commands/CancelVisit`** (MediatR):
  - reject missing / already cancelled / completed (`IsCompleted || AuditId != null`);
  - `ThisOnly` cancels one row;
  - `ThisAndFollowing` cancels `VisitRules.CancellableFrom(group, date)` (same group, date ≥ this, not completed, not cancelled) and sets `RecurrenceEndDate = date − 1` on **every** row of the group. Earlier rows are never touched;
  - one notification to the supervisor (see notifications-tasks.md).
  `VisitsController.Cancel` = policy + antiforgery + toast + `LocalRedirect(returnUrl)`. Modal: `_VisitCancelModal.cshtml`. Its "(N زيارات)" count uses the same `Cancellable()` rule.
- **Recurrence top-up interaction (important):** the top-up only generates dates **after** a group's max `ScheduledDate`. That max deliberately **includes** cancelled rows. The cancelled row keeps occupying its date, so the date is never regenerated; excluding cancelled rows from the max would recreate exactly the date that was just cancelled. A stopped group (any row has `RecurrenceEndDate`) is skipped by `VisitRecurrenceService` and by `SubmitAuditCommandHandler`'s immediate top-up.
- **Cancelled visits are excluded everywhere** via `VisitRules.NotCancelled()`. It lives in Application so both layers use it, and it is deliberately not a global query filter. Applied in:
  - Visits/Index, the export and the KPIs;
  - `VisitQueries.UpcomingFor` → SupervisorHome, MyWorkService (مهامي);
  - the supervisor's `Visits/Calendar`;
  - `QualityDashboardService` (visits KPI + today's visits);
  - `BranchesController`/`TemplatesController` `PendingVisitsCount`.
  Every `.Visits` use was grepped. The remaining unfiltered ones are by-id loads (Edit/Update/Details/AuditsController.Create — each now handles `IsCancelled`), the handlers, and the top-up max-date lookup (intentional, see above).
- **Starting an audit on a cancelled visit** is refused in `AuditsController.Create` GET (toast) and in `SubmitAuditCommandHandler` (validation error). `Visits/Details` shows "تم إلغاء هذه الزيارة" instead of the actions, so old notification links still land there (200, not 404).
- Removed after grepping: `SupervisorNextVisitRow`, `VisitsIndexViewModel.SupervisorRows`, the per-supervisor loop. 62 English strings added.

**Files:** `Domain/Entities/Visit.cs`, `Infrastructure/.../VisitConfiguration.cs`, `Migrations/*_AddVisitCancellation*`, `sql/AddVisitCancellation.sql`, `Application/Visits/VisitRules.cs` (new), `Application/Visits/Commands/CancelVisit/*` (new), `Application/.../SubmitAuditCommandHandler.cs`, `WebApi/Services/{VisitQueries,VisitListQuery (new),VisitRecurrenceService,QualityDashboardService}.cs`, `WebApi/Controllers/{Visits,Audits,Branches,Templates}Controller.cs`, `WebApi/Models/VisitsViewModels.cs`, `WebApi/Views/Visits/{Index,Details}.cshtml` + new `_VisitCreateModal`, `_VisitCancelModal`, `_VisitsCalendar`, `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`.

**Build:** 0 warnings / 0 errors (also after the last two fixes); `has-pending-model-changes` → none.

**Verified** (throwaway restored copy `BranchAuditDb_SmokeTest`; a known password set on the QM + one supervisor in the copy only; curl + Chrome):
- The migration applied at startup.
- KPIs (2/0/1/5) and tab counts (26 = 2+15+4+5) match independent SQL. Each tab, the supervisor/branch/template filters, Arabic + Latin search, period 7/all and page 2 all gave correct rows and counts.
- Calendar: Sep/Oct/Nov counts match SQL; prev/today/next links keep the filters; an invalid month → current month; chips link to Audits/Details or Edit.
- CSV: BOM, 15 Upcoming rows, localized file name in both languages. English page `dir="ltr"`; the only Arabic left is user data and stored notifications.
- Cancelling today's one-time visit:
  - it disappeared from the list, the supervisor's Calendar, SupervisorHome, مهامي and the QM dashboard's today list;
  - Details shows the cancelled banner; Audits/Create GET redirects; a POST with an answer gets "تم إلغاء هذه الزيارة."; Edit redirects;
  - one notification, whose link opens the cancelled Details.
- N in the modal is correct per row. ThisOnly on a monthly occurrence cancelled only that one. ThisAndFollowing on a weekly series cancelled 5 rows, set RecurrenceEndDate on all 14 and left earlier rows untouched. One notification each.
- Top-up: two new series trimmed in SQL to end inside the 30-day horizon.
  - ThisOnly on the last occurrence → after 2 Index reloads + SupervisorHome, the series extended from the next week and the cancelled date still exists exactly once (cancelled).
  - ThisAndFollowing on the other → no new rows.
- Rejections:
  - completed visit (also via a crafted series POST) → "لا يمكن حذف زيارة تم تنفيذها.";
  - already cancelled → message;
  - supervisor → AccessDenied;
  - no antiforgery → 400;
  - external returnUrl → /Visits.
- A failed Create re-opens the modal with the error, the posted values and the original returnUrl; a successful Create redirects to it.
- Visual: dark list + delete modal, light calendar. At 390px (in a same-origin iframe, because the window resize didn't apply) the calendar shows the day list with no page-level horizontal scroll.

**Not verified:**
- Two last fixes are built but not re-checked in a browser (the test app was stopped): the badge font (`.badge-status` is monospace and spaced the Arabic letters apart) and the LTR isolate around the date in the delete modal's summary.
- The list view at 390px was only checked for overflow, not looked at; English in light mode; a real phone.
- `SubmitAuditCommandHandler`'s immediate top-up being skipped for a stopped series (code only).

## 2026-10-02 — Branch profile reuses the Visits list (Dashboard/Branch/{id})

**Request:** the new branch profile page (see `dashboards.md` 2026-10-02 «ملف الفرع») lists every visit of one branch with the Visits/Index filters. It had to reuse `VisitListFilter` + `Services/VisitListQuery` with the branch forced, not a second visits query.

**What was built**
- `DashboardController.Branch` sets `filter.BranchId = id` (whatever the query string says) and clears `View`/`Month` (list only), then calls `VisitListQuery.BuildIndexAsync`. Same rules, tabs, period and 25-per-page paging as Visits/Index. It runs the recurring top-up first, like Visits/Index.
- `VisitListQuery.LoadOptionsAsync` (new): the filter dropdowns + create-modal option lists, moved out of `VisitsController.LoadIndexViewModelAsync` (which now calls it) so both pages fill them the same way.
- `VisitListRow` + `TemplateIncludedInScoring` (from the same projection, shown as a «غير محتسب» chip) and `GeneratedTicketsCount` (filled by the profile action for the rows on the current page only: one grouped query on `Ticket.SourceAuditAnswer.AuditId`). "Negative answers" was skipped. Count questions make "negative" ambiguous, while generated tickets are exact.
- `VisitQueries.UpcomingForBranch(branchId, today)`: the "upcoming" rule for a branch (not cancelled, not completed, today or later). The profile's «الزيارة القادمة» uses the earliest one.
- The profile shows no branch filter; tabs = الكل / تمت / اليوم / قادمة / فائتة (no «ملغية», cancelled visits are never listed). Rows: a table at md and up, cards below md. (Visits/Index itself still scrolls its table horizontally on phones; it doesn't collapse to cards.)
- `ManageVisits` only: «جدولة زيارة» (the `_VisitCreateModal` partial, branch preselected, `returnUrl` = the profile URL), edit (→ `Visits/Edit`), cancel (`_VisitCancelModal`, `returnUrl` = the profile URL), «تصدير» (→ `Visits/Export` with `branchId` set, i.e. `BuildCsvAsync` with the forced branch). «عرض التقرير» only for `ViewAnyVisit`.

**Known limitation:** `VisitsController.Create` errors still re-render Visits/Index with the modal open, and `Visits/Update` still redirects to Visits/Index. Only a successful create and a cancel come back to the profile.

**Files changed / build / verification:** see `dashboards.md` 2026-10-02 «ملف الفرع». Build 0/0.

## 2026-10-06 — Visit submit logout / data-loss fix

**Request:** a supervisor filled a visit for about 30 minutes, pressed «إرسال التقرير», and landed on Login. The visit stayed scheduled and every answer was lost. Find the cause, fix it, and make sure a failed submit can never lose the form again.

**Root cause (most likely; production logs not available):** the Data Protection key ring wasn't persisted. Nothing called `AddDataProtection().PersistKeys…`. On the shared IIS host (in-process, app pool without a loaded user profile) ASP.NET Core keeps the keys **in memory only**. Filling a long form sends no requests, so the IIS idle timeout or an app-pool recycle can start a new worker process with new keys. The old auth cookie and antiforgery token can no longer be decrypted. `[Authorize]` runs before antiforgery, so the submit POST got a 302 to `/Account/Login` and the multipart body was dropped. Reproduced locally: a token issued before a restart → 200 with persisted keys, 400 after a restart with an empty key folder. To confirm on the server, look for the startup warning "Using an in-memory repository. Keys will not be persisted to storage" (stdout logging is off in `web.config`).
- Ruled out: cookie lifetime (8 h, `SlidingExpiration = true`, `isPersistent: true` at login). The security stamp only changes on deliberate admin actions: role change, email change, reset link or temporary password (`EmployeesController.Edit`, `UserAccessService`); the interval is 5 min. That only signs someone out if an admin edited that supervisor during the visit. Antiforgery failure = 400, not a login redirect. Request size: too-large bodies get a toast + redirect back to the *form*, the client-side check, or IIS 404.13, never a login redirect.
- Half-saved visit: not possible before or after the fix. `SubmitAuditCommandHandler` writes Audit + answers + tickets + `visit.IsCompleted`/`Audit` in a single `SaveChangesAsync`, which EF wraps in one transaction. Notifications are sent afterwards and can't fail the submission. No change needed. Still possible: photos saved to disk before a failed validation become orphans (pre-existing). Two *simultaneous* posts of the same visit are not blocked by a DB constraint; the fetch submit disables the button, and a retry after a lost response is handled (see below).

**What was built**
- `Program.cs`: `AddDataProtection().SetApplicationName("BranchAudit").PersistKeysToFileSystem(...)`. Default folder `{ContentRoot}/App_Data/DataProtection-Keys` (outside wwwroot, so never served; IIS also hides `App_Data`). Override with config `DataProtection:KeysPath`. Keys are stored unencrypted (startup warning "No XML encryptor configured"). Possible follow-up: `ProtectKeysWithDpapi(protectToLocalMachine: true)` or a certificate, after checking it works on the host. `.gitignore` excludes `**/App_Data/DataProtection-Keys/`. The `.xml` key files aren't Web SDK content, so `dotnet publish` doesn't copy local dev keys. **First deploy logs everyone out once** (new key ring + application name).
- Cookie settings unchanged: 8 h + sliding is already sensible.
- `AccountController.KeepAlive` (GET, `[Authorize]`): returns `{ ok, token }` with a fresh antiforgery request token (`IAntiforgery.GetAndStoreTokens`), `Cache-Control: no-store`. With `X-Requested-With: XMLHttpRequest`, a lost session → 401 (cookie auth's built-in AJAX behaviour) and a temporary password → 403 (`MustChangePasswordMiddleware`).
- `AuditsController.Create` POST: when the request has `X-Requested-With: XMLHttpRequest` → success `200 {ok:true, redirectUrl}`, validation `422 {ok:false, errors}`, and a visit already completed with an audit → `200 {ok:true, alreadySubmitted:true, redirectUrl: its report}`. That last case covers a retry after the first attempt was saved but the response was lost. Route, parameters, `Answers[i].*` names, policy, size limits and the plain-post path are all unchanged.
- `Views/Audits/Create.cshtml` (one new script block; the existing photo and correction scripts are unchanged apart from an `audit:photos` event and the submit hook):
  1. **Keep-alive:** ping every 4 min, plus on `focus` / `visibilitychange` / `online` (at most once per 15 s). Failure → a sticky red banner at the top: «انتهت الجلسة — سجّل الدخول قبل الإرسال» + «تسجيل الدخول في تبويب جديد» (`target=_blank`). 403 gets a permissions message; network/5xx gets a "can't reach the server, answers saved on this device" message without the login link. A successful ping hides the banner, so coming back from the login tab clears it, and refreshes the form's antiforgery token.
  2. **Local draft:** `localStorage["branchaudit.auditDraft.{userId}.{visitId}"]` = `{v:1, savedAt, fields, photos}`. Fields are keyed by **QuestionId** + field name (not the index), saved 300 ms after each input/change/photo change. Restored on load: values set, then the "تم التصحيح فورًا" show/hide re-run. A yellow banner says when it was saved, and that photos are not in the draft and which questions had them (a per-row warning). There's also a «مسح المسودة والبدء من جديد» button. The draft is cleared **only** after a confirmed `{ok:true}`. Drafts older than 3 days are pruned. Not restored over a server re-render after a failed plain post. If storage is unavailable, a status line says so. A line next to the submit button always shows «اتحفظت على الجهاز HH:MM (الصور لا)».
  3. **Fetch submit:** after the existing client checks, `preventDefault` → button disabled («جارٍ الإرسال…») → keep-alive first (no point uploading tens of MB of photos into a dead session; it also gets a fresh token) → `fetch(form.action, POST, FormData(form), redirect:'manual', X-Requested-With)`. 401/redirect → session banner + error. 403, 400 (antiforgery), 413, 404, 5xx, network drop, 422 server errors → an error list above the submit button. The page stays, answers *and photos* remain, and the button is re-enabled for a retry. No fetch/FormData/Promise → the old plain post.
- **Server-side draft (proposed, not built):** saving answers *and photos* to the server as the supervisor goes (a `VisitDraft` table + an autosave endpoint, photos uploaded one by one) would survive a lost or cleared phone and wouldn't need photos re-attached. The cost: a migration, orphan cleanup for draft photos, more requests on mobile data, and it fails in exactly the situation that caused this bug (a dead session or no connection) unless combined with the local draft anyway. Build it only if re-attaching photos after a restore turns out to be a real burden.
- 19 new keys in `SharedResource.en.resx`.

**Files changed:** `WebApi/Program.cs`, `WebApi/Controllers/AccountController.cs`, `WebApi/Controllers/AuditsController.cs`, `WebApi/Views/Audits/Create.cshtml`, `WebApi/Resources/SharedResource.en.resx`, `.gitignore`.

**Build:** `dotnet build` 0 warnings / 0 errors.

**Verified:**
- App run locally (Development, port 5199), anonymous requests only: `KeepAlive` with XHR → 401, as navigation → 302 Login; `Audits/Create` POST with XHR → 401, plain → 302 Login. The key file was written to `App_Data/DataProtection-Keys`. Antiforgery token issued, app killed and restarted → token still accepted (200). Same with an empty key folder on restart → 400, the original failure mode.
- The new script passes `node --check` (Razor stubbed). It was run in Chrome on a static harness: the real script, form markup mirroring the view, `fetch` stubbed. Checked: autosave content (keyed by QuestionId, photo counts), restore after reload (radio "لا", notes, count, correction checkbox + note re-enabled, banner, photo warning only on the question that had photos), expired ping → no POST + banner + draft kept, POST carries the refreshed token, redirect/400/network/500 → error + button re-enabled + draft kept, success → draft removed + navigation.

**Not verified:** a real signed-in submit against a database. Locally `appsettings.json` points at the production DB, so no audit was submitted. Also not verified: the real view rendered in a browser (Lucide icons, RTL layout of the banners, light theme, phone width), the 422 path end to end, behaviour on the shared IIS host (whether `App_Data` is writable by the app pool and survives a Web Deploy; whether the in-memory-keys warning really appears there), and the server-side `alreadySubmitted` branch.

## 2026-10-09 — «إعادة الزيارة» (TEMPORARY, behind an on/off switch)

> **TEMPORARY FEATURE.** Built to be switched off and later removed. Switch: `CompanySettings.AllowAuditRevisit` (default **off**), card «إعادة الزيارة (مؤقت)» on `Dashboard/Admin`. Off = no button anywhere **and** every server entry point refuses. Turning it off needs no code change.

**Request:** a supervisor reopens a visit they completed, edits it with every saved answer pre-filled, and resubmits. The new result overwrites the old one on the same visit and the same audit (same ids). No history/version log.

**What was built**
- **Switch:**
  - Column `CompanySettings.AllowAuditRevisit` (`bit NOT NULL DEFAULT 0`). Migration `AddAuditRevisitSwitch` `20261009105508`, idempotent `sql/AddAuditRevisitSwitch.sql`, **not applied**.
  - Toggled by `AuditRevisitSettingsController.Update` (POST → back to `Dashboard/Admin` with a toast). Policy `ToggleAuditRevisit` = QualityManager + SystemAdmin.
  - It has its own controller because `CompanySettingsController` is QualityManager-only. The card sits outside the hub's `canManageLogo` block so SystemAdmin sees it.
- **Rules, in one place:** `Application/Audits/AuditRevisitRules.cs` holds `IsEnabledAsync`, `BlockedAuditIdsAsync` and the two Arabic messages. An audit is blocked when ANY ticket auto-created from its answers has one of:
  - `Status != Open`;
  - any `TicketAttachment`;
  - any `Invoice` on the ticket;
  - a `WorkOrder` with `Stage != TicketReceived`, or any `Quotation`/`Invoice` on it.

  Used by the buttons, `AuditsController.Revisit` GET/POST and the handler's re-check.
- **Who:** `SubmitVisits` (Supervisor), `visit.SupervisorId` == caller, `audit.SupervisorId` == caller, and the visit is completed. No time limit while the switch is on.
- **Buttons:** `Visits/Calendar` (next to «تمت — عرض التقرير», `ScheduledVisitRow.CanRevisit`) and `Audits/Report` (`AuditReportPageViewModel.RevisitVisitId`). Not added to `Audits/History`, `Visits/Details` or the SupervisorHome preview.
- **Form:** `GET/POST Audits/Revisit?visitId=` renders the **same** `Views/Audits/Create.cshtml` (`CreateAuditViewModel.IsRevisit`).
  - The Create route, action and every `Answers[i].*` field name are unchanged. One new field: `Answers[i].KeepAttachmentIds` (one hidden input per saved photo still on the form).
  - Pre-filled: answers, counts, notes, «تم التصحيح فورًا» + note, and the saved photos (thumbnails with ×, lightbox). Saved photos count toward the 5-per-question cap and the client photo rules.
  - Edit-mode UI: an edit banner, the «إرسال التعديل» label and a «رجوع بدون تعديل» link.
  - Same keep-alive, fetch submit with token refresh, and JSON/422 behaviour. Refusals from `LoadRevisitAsync` also answer 422 JSON to the fetch submit.
  - Local draft key: `.revisit.{auditId}.{UpdatedAt|SubmittedAt ticks}`. An edit draft never mixes with a new-visit draft and is obsolete after a resubmit. The draft also stores which saved photos were removed (`removedPhotos`).
  - **Question set in edit mode = the questions the audit already answered** (even if deactivated since), in the form and in the handler. The score is recomputed on the same checklist.
- **Resubmit:** `ResubmitAuditCommand`, which derives from `SubmitAuditCommand`. It is its own type so the JSON `AuditsApiController`, which binds `SubmitAuditCommand`, can't reach this mode. `ResubmitAuditCommandValidator` `Include`s the normal validator. It runs through the same `SubmitAuditCommandHandler` (`HandleCoreAsync(isRevisit)`), so these are the same code as a normal submit: ticket creation, maintenance routing (`TicketType.IsMaintenance` → maintenance department + stage-1 work order through `ITicketWorkOrderHook`), the status-log row, severity, scoring and the post-save notifications. Revisit differences:
  1. Checks: switch on, visit completed, own audit, instead of the date / already-done checks. The one-visit-one-audit rule doesn't block it, because it writes to the same audit.
  2. One **Serializable** transaction (new `IApplicationDbContext.BeginTransactionAsync`):
     - reload the audit (tracked) and **re-check `AuditRevisitRules`**;
     - delete the old auto-created tickets with their status logs, attachments, stage-1 work orders (+ stage logs), any approval-log rows, and the bell notifications pointing at those tickets/work orders;
     - `SaveChanges` #1. It's needed because `Ticket.SourceAuditAnswerId` has a filtered unique index and the new tickets reuse the same answer ids;
     - overwrite each `AuditAnswer` in place: IsChecked, CountValue, Notes, OccurrenceCount, CorrectedOnSite, CorrectionNote. Photos not in `KeepAttachmentIds` are removed and new photos added;
     - recompute `TotalScore` and update the `AuditCategoryScore` rows in place;
     - `SaveChanges` #2, then commit.

     Any failure rolls everything back and the old result stays.
  3. `Audit.VisitDate`/`SubmittedAt` are kept; `UpdatedAt`/`UpdatedBy` are set. The visit stays completed and there is no recurrence top-up.
  4. `OccurrenceCount` of a resubmitted negative answer counts only audits at that branch submitted **before** this one. Its own old answers are excluded.
  5. Removed photo files are deleted from disk **after** the commit through the new `IFileStorageService.DeleteAsync`. `LocalFileStorageService` accepts only `/uploads/audit-attachments/<file>` URLs and never throws.
- **Small shared fix:** an answer for a question outside the checklist now gives a validation error instead of a `KeyNotFoundException` (500). This applies to normal submits too.

**Not updated by a resubmit (copies / derived data):**
- `OccurrenceCount` on answers of audits submitted *after* the edited one, and the severity of tickets those later audits created. Both counted the edited audit's old negatives.
- PDFs that were already downloaded or shared, and copied screenshots. The report page and PDF export are rebuilt from the database on every request, so they show the new result.
- New tickets get **new ids**; the old ids are deleted. A ticket number copied outside the app (WhatsApp, e-mail, paper) points to a deleted ticket → 404. In-app notifications for the old tickets/work orders are deleted, and the new tickets send fresh "new ticket" notifications. No stored notification text mentions a score.
- There is no in-app cache (no `IMemoryCache`/output cache). Dashboards, branch rows, averages, sidebar badges and maintenance metrics are live queries and show the new score/tickets on the next load. New work orders start a new SLA clock from the resubmit time.

**Files changed:**
- Domain: `Entities/CompanySettings.cs`.
- Application: `Audits/AuditRevisitRules.cs` (new); `Audits/Commands/SubmitAudit/ResubmitAuditCommand.cs` and `ResubmitAuditCommandValidator.cs` (new); `SubmitAuditCommandHandler.cs`; `SubmitAuditAnswerDto.cs`; `Common/Interfaces/IApplicationDbContext.cs` and `IFileStorageService.cs`.
- Infrastructure: `Persistence/ApplicationDbContext.cs`; `Configurations/CompanySettingsConfiguration.cs`; `Files/LocalFileStorageService.cs`; `Migrations/20261009105508_AddAuditRevisitSwitch*` + snapshot.
- WebApi:
  - `Authorization/Policies.cs`, `Program.cs`.
  - Controllers: `AuditRevisitSettingsController.cs` (new), `AuditsController.cs`, `VisitsController.cs`, `DashboardController.cs`.
  - Models: `AuditsViewModels.cs`, `VisitsViewModels.cs`, `DashboardViewModels.cs`.
  - Views: `Audits/Create.cshtml`, `Audits/Report.cshtml`, `Visits/Calendar.cshtml`, `Dashboard/Admin.cshtml`.
  - `Resources/SharedResource.en.resx` (16 keys).
- `sql/AddAuditRevisitSwitch.sql` (new).

**Build:** `dotnet build` 0 errors. The 10 warnings are NuGet advisories NU1902/NU1903 for `SixLabors.ImageSharp` 3.1.12; this change didn't touch that package. `has-pending-model-changes`: none.

**Not verified:** nothing was run. As requested, the app was not started and no database was touched. Not checked:
- the migration on a real DB;
- the Serializable transaction under concurrency (a deadlock victim gets the generic «حصل خطأ في السيرفر» and can retry);
- the EF delete/insert ordering at runtime;
- the edit form in a browser (thumbnails, ×, draft restore of removed photos, phone width, light theme);
- the maintenance path end to end.

The app applies migrations at startup. If `AddAuditRevisitSwitch` hasn't been applied, any query that loads the whole `CompanySettings` row fails with "Invalid column name 'AllowAuditRevisit'".

**To remove the feature later**, delete:
- `AuditRevisitSettingsController`, the Admin card, and `Policies.ToggleAuditRevisit` + its registration;
- `AuditsController.Revisit`/`LoadRevisitAsync`, the two buttons, and `CanRevisit`/`RevisitVisitId`;
- the `IsRevisit` parts of `Create.cshtml`;
- `ResubmitAuditCommand` (+ its validator), the `isRevisit` branches in the handler, and `AuditRevisitRules`.

Optionally drop the column with a new migration. `IFileStorageService.DeleteAsync`, `BeginTransactionAsync` and the unknown-question check can stay.

## 2026-10-09 (later) — «إعادة الزيارة» for the Quality Manager, in the supervisor's name

**Request:** show the revisit/edit button to the Quality Manager too. When the QM submits, the visit must stay in the supervisor's name and everything else must work as usual.

**What was built**
- New TEMPORARY policy `RevisitAnyVisit` = **QualityManager only** (`Policies.cs`, `Program.cs`).
- `AuditsController.Revisit` GET/POST: the action-level `SubmitVisits` attribute is removed. `LoadRevisitAsync` now allows either the visit's own supervisor (with `SubmitVisits`) **or** `RevisitAnyVisit`; anyone else gets 403. The same switch (`AllowAuditRevisit`) and the same `AuditRevisitRules` apply (blocked if any ticket was worked on). The audit must belong to the visit's supervisor.
- `ResubmitAuditCommand.OnBehalfOfSupervisor` is set only by the controller after the policy check, and is never model-bound. The JSON API binds `SubmitAuditCommand`, so it can't set it.
- `SubmitAuditCommandHandler` now separates two ids. `actorId` is the current user. `supervisorId` is `visit.SupervisorId`, which is the same person except on a QM revisit.
  - The audit keeps its `SupervisorId`, `VisitDate` and `SubmittedAt`.
  - The regenerated tickets (`CreatedById`), their first status log (`ChangedById`) and the work-order hook all use the **supervisor**.
  - `Audit.UpdatedBy` is the **actor** (the QM), so who edited it is still recorded.
  - Notifications exclude the actor.
- `Audits/Details` (the QM's report page) shows «إعادة الزيارة / تعديل» when it's allowed right now; this uses `RevisitVisitIdAsync`, which `Report` shares.
- `Create.cshtml` in edit mode shows «بتعدّل زيارة المشرف X — الزيارة والتذاكر هتفضل باسمه» (`RevisitSupervisorName`). For the QM, «رجوع بدون تعديل» goes back to `Details` (`RevisitAuditId`), and after saving the QM lands on `Details` instead of the supervisor-only `Report`.
- No migration. The scoring is the same path (`CountQuestionScoring`).

**Files:** `Policies.cs`, `Program.cs`, `ResubmitAuditCommand.cs`, `SubmitAuditCommandHandler.cs`, `AuditsController.cs`, `Models/AuditsViewModels.cs`, `Views/Audits/Details.cshtml`, `Views/Audits/Create.cshtml`, `Resources/SharedResource.en.resx`.

**Build:** 0 errors (the only warnings are the existing ImageSharp NuGet advisories). **Not run.**

**Test checklist (switch ON on Dashboard/Admin):**
1. As QM, open a completed visit's report (`Audits/Details`). The button appears, and the banner shows the supervisor's name.
2. Change an answer and press «إرسال التعديل». You land on `Details` with the new score. The report and the PDF still show the supervisor's name, and the regenerated tickets show the supervisor as creator. In SQL, `Audits.UpdatedBy` is the QM's id.
3. As the supervisor, the same visit appears in their «زياراتي» / `Report` with the new result.
4. Visits with a worked-on ticket show no button, and a direct URL is refused with a toast. With the switch OFF there's no button. OperationsManager, CEO and BranchManager get 403 on `Audits/Revisit?visitId=…`.
5. The supervisor's own revisit works as before.

## 2026-10-09 — «تفاصيل الزيارة» on the admin Visits list (Visits/Info)

**Request:** the QM couldn't see why the «إعادة الزيارة» button was missing on a visit whose two tickets are still «مفتوحة», and had no page showing a visit's number. Asked for a «تفاصيل الزيارة» button next to every visit on the Visits page, in place of the report button.

**Built:**
- `VisitsController.Info(id)` (`GET Visits/Info/{id}`, `ManageVisits` = QM + Ops) → `Views/Visits/Info.cshtml` (`VisitInfoViewModel` / `VisitInfoTicketRow`). It shows the visit number, branch, supervisor, template, date, recurrence, status (or «ملغاة»), score, and an «عرض التقرير» link (`Audits/Details`). For a QM it also shows the «إعادة الزيارة / تعديل» button when the revisit is allowed now.
- When a completed visit can't be revisited, a red box gives the reason. The checks run in the same order as `AuditsController.LoadRevisitAsync`: switch off (links to `Dashboard/Admin`) → the visit moved to another supervisor after it was done → N worked-on tickets.
- A table lists the tickets the audit generated: #, type, status, severity, work-order stage, and «يمنع إعادة الزيارة؟» with the concrete reasons (status changed, N attachments, N invoices, work-order stage past «تذكرة من الفرع», N quotations).
- `AuditRevisitRules`: the "worked-on ticket" predicate is now one private `WorkedOn(...)`, shared by `BlockedAuditIdsAsync` (unchanged behavior) and the new `BlockingTicketIdsAsync(db, auditId)`. Info marks rows only from that, and the reason texts are just the explanation.
- `Visits/Index.cshtml`: every list row now has «تفاصيل الزيارة». The old row button «عرض التقرير» was removed and is now on Info. Not-completed rows keep edit/delete next to it. The calendar view (`_VisitsCalendar`) is unchanged: completed chips still open `Audits/Details`.
- English strings added to `SharedResource.en.resx`.

**Files:** `Application/Audits/AuditRevisitRules.cs`, `WebApi/Controllers/VisitsController.cs` (+ `IAuthorizationService`), `WebApi/Models/VisitsViewModels.cs`, `WebApi/Views/Visits/Info.cshtml` (new), `WebApi/Views/Visits/Index.cshtml`, `WebApi/Resources/SharedResource.en.resx`.

**Build:** 0 errors. The only warnings are the existing NuGet ImageSharp advisories (NU1902/NU1903). No policy or migration changes.

**Not verified (app not run):**
1. Open the page as QM and as Ops.
2. Check the reason box in each case: switch off, a blocked ticket, a visit moved to another supervisor.
3. Check that the button appears only for the QM.
4. Check that the EF translation works: the ticket query has a correlated `WorkOrders` sub-select with `FirstOrDefault`.

## 2026-10-09 — Group visits («زيارة مجمّعة»)

**Request:** a visit with several templates, each assigned to its own inspector (Supervisor), on one branch and one date (optionally recurring). Once all parts are submitted, one combined result. The rules the product owner decided are in the request; they are summarized here as built.

**Data model (migration `AddVisitGroups`, `sql/AddVisitGroups.sql`, after `AddAuditAnswerCountDeduction.sql`, NOT applied):**
- New `VisitGroup` (table `VisitGroups`): branch, `ScheduledDate`, `CreatedByUserId`, recurrence (`RecurrenceType`/`RecurrenceGroupId`/`RecurrenceEndDate` — same meaning as on Visit), `Status` (`VisitGroupStatus` `InProgress`=0 default / `Completed` / `ClosedPartial`, string), `CombinedScore`, `IsPartial`, `ResultVisitDate`, `ClosedAt`/`ClosedByUserId`, `RescheduledAt`/`RescheduledByUserId`, `CancelledAt`/`CancelledByUserId`, `Parts`.
- `Visit.VisitGroupId` (nullable). A part = a normal Visit (one template + one supervisor). Old and single visits stay NULL — no data migration.
- **Deviations from the suggested model:** (1) «ناقصة» is NOT a stored status — it is computed (`VisitGroupRules.IsIncomplete`: open + a not-cancelled part not submitted after its own date), the same way a single visit's «فائتة» is computed. (2) No per-category combined-score table: a category belongs to one template and a template appears once per group, so the pooled category score is exactly that part's `AuditCategoryScore` row. (3) `ResultVisitDate` (latest part `VisitDate`) was added so dashboards have a "visit date" for the group result. (4) Parts are never recurring themselves (`RecurrenceType = None`, `RecurrenceGroupId = null`) so the single-visit top-up never touches them; the group series is extended separately.

**Scheduling (`VisitsController.Create` + `_VisitCreateModal`):** «زيارة مجمّعة؟» لا = the old form unchanged. نعم = rows «القالب ← المفتش» (add/remove, live count, duplicate warning — JS only helps). `CreateVisitGroupCommand`: validator + handler both run `VisitGroupRules.ValidateRows` (≥ 2 rows, every row complete, no template twice; the same supervisor may take several rows); the handler also checks the branch and every template are active. The supervisor-role check stays in the controller (Identity is outside Application). One notification per supervisor (Arabic, stored). Success → `VisitGroups/Details`.

**Recurrence as a unit:** `VisitGroupRules.AddSeries` (first batch, ~3 months, one shared `RecurrenceGroupId`) and `VisitGroupRules.ExtendSeriesAsync` (copies the rows from the furthest occurrence; a stopped series never extends) — used by the submit-time top-up (`SubmitAuditCommandHandler.CompleteVisitAsync`, when the submitted part's group is the series' furthest occurrence) and by `VisitRecurrenceService.TopUpRecurringVisitsAsync` (same 30-day horizon).

**Submitting a part:** unchanged rules (own visit, exact date, all-or-nothing, tickets, severity, work orders, per-audit report/PDF). New: for a part the handler runs in a Serializable transaction; after the answers are saved, `VisitGroupResults.AfterPartSubmittedAsync`: last open part → `GroupVisitScoring` → stores `CombinedScore`/`ResultVisitDate`, `Status = Completed`, `ClosedAt`; after the commit every QualityManager is notified (`NotificationEntityType.VisitGroup`, Arabic text). «إعادة الزيارة» of a part of a CLOSED group recomputes and re-stores the result in the same transaction (status/partial/close info unchanged).

**Scoring (`Application/Audits/GroupVisitScoring`, the only place):** the single-audit formula moved unchanged into `Application/Audits/AuditScoreFormula` (the submit handler now calls it for `TotalScore` and each category). Group = that formula over ALL answers of the submitted, scored parts together (pooled weights): YesNo weights pooled in one denominator; Count questions never in the denominator, their stored `CountDeduction` subtracted (a NULL/old row → `CountQuestionScoring.CalculateLegacy`, like the report); floor 0, 2 decimals. Parts whose template has `IncludeInScoring = false` show everywhere but are left out; all parts excluded → `CombinedScore = null` («غير محتسبة»). Weights are the questions' CURRENT weights at the moment the result is stored (re-stored only by a revisit).

**Incomplete groups (QualityManager, `DecideVisitGroups`):** on `VisitGroups/Details`:
- «إقفال بالأجزاء المكتملة» (`CloseVisitGroupCommand`, Serializable): only when «ناقصة» and ≥ 1 part submitted. The missing parts are cancelled, the result is stored from the submitted parts, `IsPartial = true`, `Status = ClosedPartial`, `ClosedAt`/`ClosedByUserId`. QMs notified.
- «تأجيل الجزء الناقص» (`RescheduleVisitGroupPartCommand`): any not-submitted part of an open group → new date ≥ today, optionally another supervisor (notified). Who/when: part `UpdatedAt`/`UpdatedBy` + group `RescheduledAt`/`RescheduledByUserId`. This is also the only way to edit a part (`Visits/Edit` on a part redirects here).

**Cancel (`ManageVisits`, `CancelVisitGroupCommand`):** this occurrence / this and all following (stops the series via `RecurrenceEndDate`, like single visits). Cancels the group AND all its parts. Refused once any part is submitted. Cancelling a single part through `Visits/Cancel` is refused.

**Screens:**
- `Visits/Index` (list + calendar + CSV) and the branch profile list: ONE entry per group (`VisitQueries.OneEntryPerGroup` = its lead part; filters match any part; status via `EntryStatusExpression` = group closed → Completed, else the earliest open part date → Today/Upcoming/Missed). Shows «مجمّعة · 2/3», all templates + inspectors, the combined score (+ «جزئية»), Missed = «ناقصة». Delete posts to `VisitGroups/Cancel` (the shared cancel modal now switches its form action from `data-cancel-action`).
- Supervisor `Visits/Calendar`, `Dashboard/SupervisorHome`, `Visits/Details`: each part stays its own card, plus «زيارة مجمّعة — مع: أحمد، محمد — 1 من 3 مكتمل» (`Services/VisitGroupContext`, one query per page). A supervisor with 2 parts sees 2 cards.
- `VisitGroups/Details` (`ViewAnyVisit` + `IBranchAccessService`): header, combined score + partial flag + who/when, the QM decision box when «ناقصة», parts table (template, inspector, date, status, the part's own score, tickets, report link; reschedule form per open part for the QM), tickets across all parts, delete.
- `Visits/Info` of a part links to its group page.
- Combined PDF `VisitGroups/ExportPdf/{id}` (closed groups only): `AuditPdfService.GenerateGroupPdfAsync` (new partial file `Services/AuditPdfService.Group.cs`) = cover page (title, group #, logo, the existing gauge with the combined score or «غير محتسبة», date/branch/parts/closing, partial note in the `.rb-note` colors, table of template / inspector / status / score) then each submitted part's existing `ReportPages`. Same tokens, `PdfDirection` sides, no `AutoItem` on variable text. The report builder (`LoadAuditForReportAsync` + `BuildReportAsync`) moved unchanged from `AuditsController` to `Services/AuditReportBuilder` (scoped) so the parts are built exactly like a single report.

**Dashboards (rule 4):** see `dashboards.md` → "2026-10-09 — Group visits: one shared scored-results source".

**Files:** Domain: `Entities/VisitGroup.cs` (new), `Entities/Visit.cs`, `Enums/VisitGroupStatus.cs` (new), `Enums/NotificationEntityType.cs`. Application: `Audits/AuditScoreFormula.cs`, `Audits/GroupVisitScoring.cs`, `Audits/ScoredResults.cs` (new), `Audits/AuditRules.cs` (doc), `Audits/Commands/SubmitAudit/SubmitAuditCommandHandler.cs`, `Visits/VisitGroupRules.cs`, `Visits/VisitGroupResults.cs`, `Visits/Commands/VisitGroups/*` (4 commands, new), `Visits/Commands/CancelVisit/CancelVisitCommandHandler.cs`, `Common/Interfaces/IApplicationDbContext.cs`, `Common/Interfaces/INotificationService.cs` (+ `NotifyRoleAsync`). Infrastructure: `Persistence/Configurations/VisitGroupConfiguration.cs` (new), `Persistence/ApplicationDbContext.cs`, `Migrations/20261009153518_AddVisitGroups*`. WebApi: `Controllers/VisitGroupsController.cs` (new), `Controllers/VisitsController.cs`, `Controllers/AuditsController.cs`, `Controllers/DashboardController.cs`, `Authorization/Policies.cs`, `Program.cs`, `Models/VisitGroupsViewModels.cs` (new), `Models/VisitsViewModels.cs`, `Models/DashboardViewModels.cs`, `Models/OperationsHomeViewModel.cs`, `Models/QualityManagerDashboardViewModel.cs`, `Services/VisitQueries.cs`, `Services/VisitListQuery.cs`, `Services/VisitRecurrenceService.cs`, `Services/VisitGroupContext.cs` (new), `Services/AuditReportBuilder.cs` (new), `Services/AuditPdfService.cs` (partial), `Services/AuditPdfService.Group.cs` (new), `Services/ScoredResultLinks.cs` (new), `Services/BranchRowsQuery.cs`, `Services/BranchHomeService.cs`, `Services/OperationsHomeService.cs`, `Services/QualityDashboardService.cs`, `Services/AssessmentSuggestionService.cs`, `Services/NotificationService.cs`, `Services/EntityLinks.cs`, `Services/SidebarNavigation.cs`, `ViewComponents/NotificationBellViewComponent.cs`, views `Visits/_VisitCreateModal`, `Visits/Index`, `Visits/_VisitsCalendar`, `Visits/_VisitCancelModal`, `Visits/Info`, `Visits/Details`, `Visits/Calendar`, `VisitGroups/Details` (new), `Dashboard/SupervisorHome`, `Dashboard/Branch`, `Dashboard/Index`, `Dashboard/BranchesOverview`, `Dashboard/OperationsHome`, `Dashboard/_QmBranchTable`, `Dashboard/_QualityManagerDashboard`, `Resources/SharedResource.en.resx` (+ ~70 keys). `sql/AddVisitGroups.sql`.

**Build:** 0 errors, 0 code warnings (only the existing NuGet ImageSharp advisories NU1902/NU1903).

**Verified offline (no database):** `ToQueryString()` on a design-time context for every new query shape — the `ScoredResults` UNION ALL (plain, per supervisor, trend GroupBy, latest-per-branch correlated count, the compliance-snapshot CROSS APPLY, filtered average), `OneEntryPerGroup` + `EntryStatusExpression` (tab filter + GroupBy counts), `IsIncompleteExpression`, `Cancellable` — all translate. The combined PDF rendered without a QuestPDF exception for sample data (3 parts incl. a not-scored one and a missing one, a long failed-items table, and a no-score cover); the pages were NOT looked at.

**Not verified:** migration not applied anywhere; the app was not run; no signed-in multi-supervisor submit; no real Serializable-concurrency test (two supervisors submitting the last two parts at the same moment — the loser gets an error and must resubmit; the fetch submit keeps the form); the PDF's visual layout; English UI.

**Manual smoke test (after `sqlcmd -I -i sql/AddVisitGroups.sql`):**
1. As QM: Visits → «زيارة جديدة» → «نعم»: try 1 row (blocked client- and server-side: post a crafted form with 1 row → error in the modal), the same template twice (blocked). Then 3 rows for today: T1 → supervisor A, T2 → supervisor A, T3 → supervisor B. One list entry «مجمّعة · 0/3»; A and B each get one notification.
2. Supervisor A home/calendar: two cards, each «مع: B — 0 من 3 مكتمل»; B: one card «مع: A — …». Each submits their parts today (Audits/Create as usual; tickets/work orders created as before).
3. After the last part: the group is «مكتملة», QMs get «اكتملت الزيارة المجمّعة…». Hand-check `CombinedScore` from the stored answers: `SELECT q.QuestionType, q.Weight, a.IsChecked, a.CountDeduction FROM AuditAnswers a JOIN AuditQuestions q ON q.Id = a.QuestionId JOIN AuditCategories c ON c.Id = q.CategoryId JOIN AuditTemplates t ON t.Id = c.TemplateId WHERE t.IncludeInScoring = 1 AND a.AuditId IN (SELECT AuditId FROM Visits WHERE VisitGroupId = <group id> AND AuditId IS NOT NULL AND CancelledAt IS NULL)` → base = Σ(YesNo weight where IsChecked) / Σ(YesNo weight) × 100 rounded to 2, minus Σ CountDeduction, floor 0. It must NOT equal the average of the three part scores in general.
4. Dashboards count it once: QM dashboard compliance/branch table/heatmap, Dashboard/Index trend, Ops home ring, BranchHome last score + rank + categories, branch profile average + «الزيارات المكتملة» KPI, Audits/Index average (filter by branch), SupervisorHome average for A and B. Compare with a SQL count of `ScoredResults` rows.
5. Missed part: schedule a group for yesterday (or move the date in SQL), submit one part only → list shows «ناقصة» and it appears under «تحتاج متابعة». Group page as QM → «إقفال بالأجزاء المكتملة» → `ClosedPartial`, `IsPartial`, missing part shows «لم يُنفَّذ (أُقفلت الزيارة)», supervisor no longer sees it; PDF cover shows the partial note. Second group: «تأجيل الجزء» to tomorrow with another supervisor → that supervisor is notified, the group is no longer «ناقصة», submitting it tomorrow completes the group.
6. Recurring weekly group: ~13 occurrences each with 3 parts; submitting a part of the last generated occurrence (or opening Visits/Index within 30 days of the end) extends the series with the same rows.
7. Cancel: delete a group (this only, and this and following) → all its parts disappear from the supervisors; a group with a submitted part has no delete button and a crafted POST is refused; `Visits/Cancel` on a part is refused.
8. «إعادة الزيارة» (switch on) on a part of a completed group → the group's `CombinedScore` changes in the same save.
9. Combined PDF from the group page: cover + one report per submitted part; Arabic and English UI; a group whose templates are all `IncludeInScoring = false` → «غير محتسبة».
10. SystemAdmin: `VisitGroups/Details/{id}` → AccessDenied. Ops: can view and delete, cannot close/reschedule (no buttons; crafted POST → AccessDenied).
