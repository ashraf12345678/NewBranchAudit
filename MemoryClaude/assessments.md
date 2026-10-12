# BranchAudit — Employee Assessments (التقييمات)

> Created 2026-10-02. Read this when touching the exam question bank, exams, assignments, attempts,
> grading, the taker's screens («تقييماتي»), the QM results page, or the audit-link hints.
> Spec: `docs/design/assessments/PROMPT.md` + 8 mockups in the same folder.

## 2026-10-02 — Feature built (phases 1–3)

**Request:** online exams the Quality Manager builds and assigns; Branch Managers take them and get
scored. Assignments target a **user** (not a branch) so other roles can take exams later without a
model change. Separate from audits; exam scores never touch branch/visit scores; snapshots; server-side
truth for answers and time.

### Design decisions (from the spec — don't change without asking)
- **Separate entities** from AuditTemplate/Category/Question/Answer.
- **No effect on any audit score/chart/ranking.** Only read-only «آخر امتحان: X%» chips (monitoring card, branch profile).
- **Snapshots:** starting an attempt copies questions + options (text, En text, category name, image, explanation, IsCorrect) into `AssessmentAttemptQuestion/Option`. Grading, results, review, hardest questions and the bank's correct-rate read **only** snapshots.
- **Server-side truth:** `IsCorrect` never reaches the browser before submit (the exam page is rendered from `ExamViewModel`, which has no such field; preview too). Grading is server-only; the deadline is `AssessmentAttempt.DeadlineAt`.
- **Soft delete only:** categories/questions `IsActive`; exams `Status = Archived` (never hard-deleted).

### Entities (Domain/Entities, all BaseEntity) — migration `AddAssessments`, SQL `sql/AddAssessments.sql`
- `AssessmentCategory` (Name, NameEn, Order, IsActive, RelatedAuditCategoryName — free-text link to `AuditCategory.Name`, hints only).
- `AssessmentQuestion` (CategoryId, Type, Text/TextEn, ImagePath, Explanation/En, IsActive; `Reference` = `A{Id:000}`, get-only — different prefix from audit `Q001`).
- `AssessmentOption` (QuestionId, Text/TextEn, IsCorrect, Order) — replaced as a set on edit (cascade from question).
- `Assessment` (Name/NameEn, Instructions, PassingPercent 70, TimeLimitMinutes?, MaxAttempts 1, CooldownHours 0, ShowAnswersAfterSubmit, ShuffleQuestionsAndOptions, ShowResultImmediately, Source, Status, CreatedByUserId).
- `AssessmentFixedQuestion` (unique AssessmentId+QuestionId, Order), `AssessmentCategoryRule` (unique AssessmentId+CategoryId, Count).
- `AssessmentAssignment` (AssessmentId, AssignedToUserId, BranchIdSnapshot, AssignedByUserId, DueDate, **AvailableFrom**, Recurrence, RecurrenceGroupId, ReminderEnabled, ReminderSentAt, CancelledAt/By). Indexes: (AssignedToUserId, DueDate); unique filtered (RecurrenceGroupId, AssignedToUserId, DueDate) so a racing top-up can't duplicate.
- `AssessmentAttempt` (AssignmentId, AttemptNumber — unique per assignment, StartedAt, DeadlineAt, SubmittedAt, AutoSubmitted, **CurrentIndex**, CorrectCount, TotalCount, ScorePercent decimal(5,1), Passed, ResultReleasedAt).
- `AssessmentAttemptQuestion` (snapshot + IsFlagged + IsAnsweredCorrectly; SourceQuestionId FK **Restrict**), `AssessmentAttemptOption` (snapshot + IsCorrect + IsSelected).
- Enums (strings, zero first, `HasDefaultValue`): `AssessmentQuestionType {SingleChoice, TrueFalse, MultipleChoice}`, `AssessmentQuestionSource {Fixed, RandomByCategory}`, `AssessmentStatus {Draft, Published, Archived}`, `AssessmentRecurrence {None, Monthly, Quarterly, SemiAnnual, Annual}`; `NotificationEntityType.AssessmentAssignment = 3` (appended).
- **Additions beyond the spec's field list:** `AvailableFrom` (a lazily created recurring follow-up opens the day after the previous due date — «هيتفتح تلقائيًا»), `CurrentIndex` (resume on the same question), the unique recurrence index, and `AppClock.ToBusinessTime(utc)`.

### Rules (one place each)
- `Application/Assessments/AssessmentRules`: `Open()` (not cancelled, no passed submitted attempt, submitted < MaxAttempts), grading (`IsAnsweredCorrectly`: single/TF = exactly one selected and it's correct; multiple = selected set == correct set; nothing = wrong), `ScorePercent` (1 dp, away from zero), `IsPassed` (≥), `PeriodMonths`, grace 30 s, "soon" = 2 days.
- `WebApi/Services/AssessmentProgress` (`AssignmentProgress`): one query per set of assignments (attempts as a nested split query) and every derived state: `State` (Upcoming / NotStarted / InProgress / PendingRelease / Passed / FailedCanRetry / Failed / Cancelled), `IsLate`, `RetryAt` (cooldown after a failed attempt), `StartBlockedReason` (checks pending release **before** "already passed", so an unreleased pass is never leaked).
- `AssessmentDraw`: usable question = active, category active, ≥ 2 options. Fixed = picks in order (inactive skipped); random = per rule, `Count` random usable questions (fewer if the category shrank). Shuffle reorders questions and options, except true/false keeps صح/غلط order.

### Flows
- **Start** (`AssessmentAttemptService.StartAsync`, POST + antiforgery): ownership, not cancelled, available, attempts left, cooldown passed, not waiting for release; an existing running attempt is resumed. Draw + snapshot + DeadlineAt in one `SaveChanges`. Concurrent double-start → unique index → resume.
- **Save** (`MyAssessments/SaveAnswer/{attemptId}`, JSON, `RequestVerificationToken` header): selection (validated: options belong to the question, single/TF ≤ 1), flag, current index. Rejected after submit / cancel, or after DeadlineAt + 30 s (the attempt is graded on the spot and the client is redirected).
- **Client** (`wwwroot/js/assessment-exam.js`): one question per screen, navigator (bottom sheet < lg), flag, timer from the server's remaining seconds (re-synced on every save, every 60 s and on tab focus via `MyAssessments/Status`), saves on a promise chain with a localStorage queue + 5 s retry + `online` event, so a reload/network drop loses nothing; submit dialog with the unanswered count; at 0 it flushes and submits (`auto=true`).
- **Submit / grade:** marks `AutoSubmitted` when the client's time-up submit or a late manual submit; `ResultReleasedAt = SubmittedAt` when `ShowResultImmediately`, else null. Notifies the assigner (Arabic, stored). Then `TopUpAsync` for the user (completing a recurring occurrence creates the next).
- **Auto-submit sweep** (`FinalizeExpiredAsync`): any unsubmitted attempt past DeadlineAt + 30 s is graded with the saved answers, `AutoSubmitted = true`, `SubmittedAt = DeadlineAt`. Runs from «تقييماتي», the exam page, `Status`, Start, MyWork («مهامي» / BranchHome) and the QM results/release.
- **Recurrence + reminders** (`AssessmentAssignmentService.TopUpAsync`, lazy, no job host — same pattern as `VisitRecurrenceService`): latest occurrence per (series, user) that is completed or past due → next one at due + period (whole missed periods skipped), `AvailableFrom` = previous due + 1; a cancelled latest occurrence, an archived exam or a user who's no longer an active branch manager stops the series. Reminder: open, available, `ReminderEnabled`, due ≤ 2 days (or late), never reminded → one notification + `ReminderSentAt` (the QM's «تذكير» sets it too).
- **Overdue:** stays takeable (late) until the QM cancels; shown «متأخر».
- **Release:** `AssessmentResults/Release` sets ResultReleasedAt on every pending attempt of the exam + one notification each. Until then the taker's result model holds **no score** at all, and a failed taker can't retry.

### Screens
- QM (policy `ManageAssessments` = fullAdminRoles; sidebar group «التقييمات» with «بنك الأسئلة / الامتحانات / النتائج», sub-items visible inside the area):
  - `AssessmentQuestionsController` — Index (categories with counts, type tabs incl. «بصورة» = has image, search by text or A-number, active/inactive toggle, correct rate from snapshots of answered questions, "in exams" = non-archived exams with the question fixed or drawing from its category), side editor (type, category, text/En, options add/remove/reorder/mark correct, image with type/size/real-content checks, explanation/En), CreateCategory/UpdateCategory/ToggleCategory, Save, ToggleQuestion. Layout: 3 columns ≥ 1600px; 1024–1599 categories above the table with the editor beside; stacked below.
  - `AssessmentsController` — Index (status, questions, assignments, completion %, average best score; archived toggle), Create/Edit → `Builder` (data, settings tiles, toggles, source cards, fixed picker with search + drag/up-down, random rules with «متاح N», live summary + category mix bar + section-6 hint), Save (draft/publish/assign), Preview (POST, new tab, sample draw, nothing saved), Copy, Archive, Restore, Assign (modal `_AssignModal`: specific managers chips / all, due ≥ today, recurrence, reminder toggle, «هيتبعت لـ N», suggested managers pre-selected; skipped-open count in the toast; forged ids rejected). Locked once attempts exist (source/rules/pass mark).
  - `AssessmentResultsController` — Index (exam picker, 5 KPIs, tabs الكل/ناجح/راسب/لم يكمل, branch filter, table with best attempt, «تفاصيل» → Attempt review, «تذكير», cancel), Export (CSV, UTF-8 BOM), Release, Remind, Cancel; «أصعب الأسئلة» (≥ 3 answers, lowest 5); hint «رسب مرتين، وفرعه بيقع في …» with «ابعتله مهمة تدريب» (existing `_BranchTaskModal`, department managers only).
- Branch Manager (policy `TakeAssessments` = BranchManager; sidebar «تقييماتي»):
  - `MyAssessmentsController` — Index (history cards + tabs + summary), Exam (start screen `Start.cshtml` or the full-screen exam on `_ExamLayout`), Start, SaveAnswer, Status, Submit, Result, Open (notification target: assignee → exam/result, ManageAssessments → results; class policy bypassed with `[AllowAnonymous]` + explicit checks).
  - BranchHome: `_MyAssessmentsCard` in the side column + «آخر امتحان» hero tile (replaces the «مهام مطلوبة» tile for branch managers, as in mockup 5); exams late or due ≤ 2 days enter «مطلوب منك النهارده» with «ابدأ/كمّل الامتحان».
- Result body shared by the taker and the QM review: `Views/Shared/_AssessmentResultBody.cshtml` (ring, confetti on pass — off under reduced motion, tiles, per-category bars + weakest hint, review tabs الغلط بس / كل الأسئلة with explanation).

### Audit link (section 6, read-only) — `AssessmentSuggestionService`
Branch is weak in audit category X when, over its last ≤ 5 scored audits (`BranchRowsQuery.LatestAuditsPerBranch`), X's score in the latest is < 75 or one of X's questions failed in ≥ 2 of them. Used for the builder hint, the «مقترحين» chips and the results hint. `AssessmentQueries.LastResultByBranchAsync` gives «آخر امتحان» (current manager, released results only) for `BranchesOverview` cards and `Dashboard/Branch`.

### Build / verification
- `dotnet build`: 0 warnings / 0 errors after each phase. `has-pending-model-changes`: none.
- **Verified** (app on :5199 against a restored copy `BranchAuditDb_AssessTest`; the copy needed the early-draft migration removed, see "Known issue" below), 104-check HTTP script + Chrome:
  - Authorization: BM/CEO/SystemAdmin denied all QM pages; QM/CEO/SystemAdmin denied `MyAssessments`; another BM gets 404 on my assignment/attempt/result and can't save into my attempt.
  - Bank: all 3 types + image upload; validation (2 correct on single, empty option, no correct, fake image); A-numbers; image filter.
  - Builder: publish needs ≥ 1 question; random count > available rejected; preview renders and contains no correct-answer data; locked after attempts; copy → draft.
  - Assign: 2 managers; re-assign skipped; forged id and past date rejected; notifications; due-soon reminder.
  - Exam: no `IsCorrect` in HTML; save JSON; bad antiforgery → 400; foreign option / 2 options on single → 400; reload keeps answer, flag and current question (also in Chrome); submit → result; save after submit → redirect; assigner notified.
  - Snapshots: editing every bank question's text AND correct answers left an old result page byte-identical.
  - Unanswered = 0% fail; cooldown message + start blocked; 1-minute exam left alone → server auto-submitted, pending release hides the score, release shows it with «اتسلّم تلقائيًا».
  - Results: KPIs/table, CSV, attempt review, remind, cancel (assignment disappears from the taker's list, cancel notification), Open dispatch for assignee and QM.
  - Recurrence: quarterly assignment moved into the past → exactly one follow-up (due + 3 months) across 3 page loads.
  - Monitoring card ring scores and every QM dashboard % unchanged (the only difference was the QM's new bell notifications).
  - English (LTR) renders for all new pages; Chrome: exam page desktop + 390px (bottom sheet, 64px options, no horizontal scroll), BranchHome card, history, result, bank, builder assign modal, results (dark + light).
- **Not verified:** a real phone / touch; the timer actually reaching 0 in the browser (the server-side sweep path was verified, the client's own auto-submit wasn't watched); network-loss queue in a browser (logic only); drag-and-drop reorder in the builder by mouse; confetti/ring animations and reduced motion; email/WhatsApp-style notifications (in-app only).

### Known issue (2026-10-02)
The real dev DB `BranchAuditDb` already has an **early draft** of this migration applied (`20261002182802_AddAssessments`, empty tables — the app was started between my first generate and the regenerate). The final migration is `20261002185615_AddAssessments`, so startup against that DB would fail with "table already exists". Fix (tables are empty): drop the 10 `Assessment*` tables and delete that `__EFMigrationsHistory` row, then start the app — exactly what was done on the test copy (see the final report for the SQL). Not done on the real DB without the user's OK.

## 2026-10-03 — Grading screen: score click jumped the page; scores now save per click (AJAX)

**Request:** on «تصحيح الإجابات المكتوبة» (`AssessmentResults/Grade`) clicking a score button (0 / 0.5 / 1 …) looked like a full reload: the page flashed and the scroll went to the top or to «حفظ والتالي». Make a score click save with no reload and update the totals in place.

**Root cause found (not what the report guessed):** the score buttons were never submit buttons. Each one is a `<label class="as-grade-step">` wrapping a radio with Tailwind `sr-only` (`position:absolute`), and nothing on the page or in `site.js` auto-submits. The page scrolls inside `<main class="overflow-y-auto">` (`_Layout`), and no element between `<main>` and the radio was positioned, so the radio's containing block sat outside the scroller. Clicking the label focuses the radio, and the browser scrolls to show it, which made the page jump. **Also a hidden data-loss risk:** nothing was saved on a click. Points only reached the DB on «حفظ والتالي» / «السؤال السابق» (`SaveGrade`), so leaving or refreshing the page dropped any points not yet saved. "The score persists" was only the radio staying checked on the page. The totals (part badge `data-part-total`) were updated client-side; the running total, «متبقي», the parts-list dots and the «اعتماد» button only updated after `SaveGrade`'s redirect.

**Built:**
- `site.css`: `.as-grade-step { position: relative; }` keeps the radio inside its button, so no scroll jump.
- `IAssessmentGradingService.SaveRubricItemAsync(attemptId, partId, itemId, points)` uses the same checks as `SavePartAsync`: attempt must be AwaitingGrading, part must belong to the attempt and be manual, item must belong to the part, 0 ≤ points ≤ item.Points in 0.5 steps; "" clears. It runs `ApplyRubric` and refreshes `attempt.TotalPoints`. The red-line toggle and the comment are left untouched.
- `AssessmentResultsController.SaveGradeItem(id, partId, itemId, points)`: POST, `[ValidateAntiForgeryToken]` (token in the `RequestVerificationToken` header), class policy `ManageAssessments`. Returns 400 `{ok:false,error}` or `{ok, partTotal, partGraded, runningTotal, remaining, remainingText, allGraded}`.
- `Grade.cshtml`: a radio change → `fetch` POST. While a request is in flight that item's radios are disabled (`aria-busy`, opacity-60). On success it updates the part badge, «الدرجة لحد دلوقتي», «متبقي», the sidebar dot (`data-part-dot`) and shows/hides the «اعتماد» form, which is now always rendered when editable and hidden until all parts are graded (`CompleteAsync` still re-checks). On failure it restores the previous choice and shows `showToast(error)`. «حفظ والتالي» / «السؤال السابق» are unchanged. With no JS, the old behaviour stays (points are saved by «حفظ والتالي»).
- `SharedResource.en.resx`: «مقدرناش نحفظ الدرجة — حاول تاني.»

**Files:** `Services/AssessmentGradingService.cs`, `Controllers/AssessmentResultsController.cs`, `Views/AssessmentResults/Grade.cshtml`, `wwwroot/css/site.css`, `Resources/SharedResource.en.resx`.

**Build:** `dotnet build` 0 warnings / 0 errors. The app starts.

**Not yet verified:** no browser or HTTP test. The dev DB has no attempt with manual parts: 1 Released attempt, 0 Written/ChoiceWithJustification parts. The scroll-jump explanation is from reading the code and is not reproduced. Manual test list in the 2026-10-03 report.

## 2026-10-03 — Printable result report («ملخص تنفيذي — نتيجة تقييم»)

**Request:** `docs/design/assessments/print/PROMPT-print-result-report.md` + mockup `print-B-executive.png`. A one-page A4 print view of one graded attempt, with a print/download button for the QM on the attempt page. Spec changes to the mockup: company logo in the header, a watermark, and the signer «مسئول التدريب» instead of «مدير الجودة».

**Built:**
- `AssessmentResultsController.Report(attemptId, print)` — `GET AssessmentResults/{attemptId}/Report` (attribute route), class policy `ManageAssessments`. Unknown attempt = 404. Status not Graded/Released = the same layout with «التقرير متاح بعد اكتمال التصحيح». Data comes from `IAssessmentReadService.BuildResultAsync(managerView: true)` (snapshots only), plus `CooldownHours` and the UTC `SubmittedAt`.
  - Strengths: the top 2 sections with % ≥ the exam's `PassingPercent`. **Addition:** a section with a failed red line is never a strength.
  - Weaknesses: sections under the pass %, **or with a failed red line**, weakest first, max 3.
  - Bar colour: ≥90 green, ≥80 blue, ≥70 amber, else red. A failed red line forces red + «خط أحمر» (`ReportSectionRow.ToneClass`). Gold marker at `PassingPercent`.
  - Recommendation: `GraderComment` if set. Otherwise generated (`GenerateRecommendation`) from red-line sections, retake/band and weak sections.
  - «إعادة الاختبار متاحة بعد {date}»: when a retake is needed (`!Passed || BandRequiresRetake`) **and attempts remain** (`AttemptNumber < MaxAttempts`). Date = SubmittedAt + CooldownHours, in Cairo time.
  - Signer «مسئول التدريب — {name}»: the attempt's grader (`GradedByUserId`), else the current user. Second line «اطلع عليه: مدير العمليات».
  - Reference `ASM-{submit year}-{attemptId:0000}`. Issue time = `AppClock.Now`.
  - Company: `CompanySettings.CompanyName` → appsettings `Company:Name`. Logo: `CompanySettings.LogoUrl` (only when the file exists, via `GetLogoAsync`) → `Company:LogoPath` (only when the file exists) → none, so only the name shows.
  - Watermark image: `CompanySettings.WatermarkUrl` (the admin's existing «علامة مائية للتقارير») when its file exists, else the logo. **Why:** the uploaded logo on the dev DB is an opaque dark square, which printed as a grey box at 7% opacity. Text: `Company:WatermarkText` through `L[...]`.
- `Views/Shared/_PrintLayout.cshtml`: no app shell, no Tailwind. Cairo + Tajawal (wordmark), Lucide CDN, `lang`/`dir` from `UiLanguage`.
- `Views/AssessmentResults/Report.cshtml` and `wwwroot/css/print-report.css`:
  - `@page A4 / 12mm` and `print-color-adjust: exact`. `.no-print` toolbar with «طباعة / حفظ PDF» + «رجوع» (back to `Attempt`).
  - Watermark: `position: absolute` in the sheet on screen, `fixed` in print, opacity .07, image 116mm wide (≈55% of A4), text rotated −30°.
  - Cards are transparent so the watermark shows through.
  - One-page guarantee: `fit()` zooms `#pr-content` down when it is taller than 273mm (on load + `beforeprint`).
  - `?print=1` calls `window.print()` once after fonts load, then `history.replaceState` drops the query so a reload doesn't reprint.
- `Attempt.cshtml`: «تحميل / طباعة التقرير» (Lucide `printer`, new tab, `?print=1`), shown when `AuthorizeAsync(User, Policies.ManageAssessments)` succeeds. While the attempt is not Graded/Released it is disabled, inside a `<span title="التقرير متاح بعد اكتمال التصحيح">` (disabled buttons don't show tooltips everywhere).
- Config: `Services/CompanyOptions` + appsettings `Company { Name, LogoPath, WatermarkText }`. `wwwroot/img/company-logo.png` is a generated **placeholder** ("LOGO" on dark green) — replace it with the real logo, or upload one from the Admin hub, which wins.
- `SharedResource.en.resx`: 35 new keys (report text, button, recommendation sentences). «خط أحمر», «رجوع», «أقل من {0}» had no English entry before, so they were added too.

**Files:** `Controllers/AssessmentResultsController.cs`, `Models/AssessmentReportViewModel.cs` (new), `Services/CompanyOptions.cs` (new), `Program.cs`, `appsettings.json`, `Views/Shared/_PrintLayout.cshtml` (new), `Views/AssessmentResults/Report.cshtml` (new), `Views/AssessmentResults/Attempt.cshtml`, `wwwroot/css/print-report.css` (new), `wwwroot/img/company-logo.png` (new placeholder), `Resources/SharedResource.en.resx`.

**Build:** `dotnet build` 0 warnings / 0 errors.

**Verified** (app on :5199 against `BranchAuditDb_V2Test`, QM `quality.manager@branchaudit.local`):
- HTTP: Report for the Released attempt #1 = 200. AwaitingGrading attempt #2 = 200 with the pending message. id 999999 = 404. Anonymous = 302 to Login.
- Attempt #1 shows the enabled link `/AssessmentResults/1/Report?print=1`. Attempt #2 shows the disabled button + tooltip.
- English UI renders (`dir="ltr"`, translated strings).
- Headless Chrome: screenshot matches the mockup layout. `--print-to-pdf` gives 1 page, both for the real data and for a stress copy (6 sections + red-line alert + 2 bands).

**Not verified:**
- A BranchManager request to the Report URL: no BM password on the test DB. The class-level `ManageAssessments` policy covers it, and BM denial of this controller was verified on 2026-10-02.
- The real print dialog opening from `?print=1` in an interactive browser (headless print-to-pdf only).
- Firefox/Safari print. `zoom` needs Firefox ≥ 126.
- An attempt with 5 real sections, a real red-line failure, or a grader comment (the test DB has 1 section, no red line).

## 2026-10-03 — Result report is now a direct PDF download (QuestPDF)

**Request:** `docs/design/assessments/print/PROMPT-print-result-report-v2-download.md`. Same content and design as the first 2026-10-03 report (mockup `print-B-executive.png`), but «تحميل التقرير» downloads a server-side PDF straight away. No print step, no preview, no new tab. **The HTML print view from the previous section is gone** (also listed under "Stale" in `current-state.md`).

**Built:**
- `Services/AssessmentReportBuilder` (`IAssessmentReportBuilder.BuildAsync(attemptId, currentUserId)`, scoped). Every calculation from the old `Report` action moved here unchanged: section %, strengths/weaknesses, red lines, band, recommendation, retake date, signer, company name/logo/watermark resolution and the reference number.
  - Also holds `FileName(vm)`: `تقييم {full name} {yyyy-MM-dd}.pdf`. The date is the **exam date** (SubmittedAt in Cairo time), never the download date, so the same attempt always gets the same name. Windows-invalid characters become spaces and runs of spaces are collapsed.
- `Services/AssessmentReportPdfService` (`IAssessmentReportPdfService.GenerateAsync(attemptId)` → `byte[]?`; `BuildAsync` also returns the model). Scoped.
  - Page: one A4 page, 12mm margins. `ContentFromRightToLeft()` in Arabic and left-to-right in the English UI (same `PdfDirection` rule as the audit PDF).
  - The whole content is wrapped in `ScaleToFit()`, so many sections shrink instead of spilling onto page 2.
  - Ring: `ScoreRing.Svg` (new optional `trackColor` for the dark hero), score as `Text` on a layer above it.
  - Bars: SVG generated in code (track, fill from the reading start, gold pass tick).
  - Icons: Lucide paths as inline SVG. The app symbol is a copy of `raqib-symbol.svg` with `var()`/`currentColor` replaced by fixed colours, because Skia's SVG renderer supports neither.
  - Numbers: `0.#` InvariantCulture. "17/20", the score and `ASM-…` are wrapped in LRI…PDI.
  - Chips use `Inlined()`, never `AutoItem()`.
  - Watermark on `page.Background()`:
    - Image = admin watermark, else the logo, faded to 7% by the new `ICompanyLogoService.GetFadedImageAsync(webPath, opacity)`. This is the audit watermark pipeline (white knock-out, trim, fade); `GetWatermarkAsync` now calls it.
    - Text = `Company:WatermarkText`, a very light solid colour (no alpha), rotated −30° around its centre with `OffsetX/OffsetY` + `Rotate` (`TranslateX/Y` is obsolete in QuestPDF 2026.6+).
    - Missing image = text only.
  - Header logo: new `ICompanyLogoService.ReadImageAsync(webPath)` (raw PNG/JPG bytes or SVG text, null when missing). A logo that fails to decode is skipped with a warning.
- **Fonts:** none added. Cairo 400–800 TTFs (OFL) were already in `Fonts/report` (copied to output by the csproj) and are registered once by the `AuditPdfFonts` singleton, which the new service depends on. The spec's `wwwroot/fonts` location isn't used, because the files already exist there.
- **QuestPDF:** already a dependency (2026.9.0), so no new package. `QuestPDF.Settings.License = LicenseType.Community` moved from `AuditPdfService`'s static constructor to the top of `Program.cs` (once, at startup).
- `AssessmentResultsController.Report(attemptId)`: `GET AssessmentResults/{attemptId}/Report` → `File(pdf, "application/pdf", fileName)`. ASP.NET sends `filename*=UTF-8''…`, so the Arabic name survives. Unknown attempt = 404. Not fully graded = redirect to `Attempt` with the toast «التقرير متاح بعد اكتمال التصحيح». Class policy `ManageAssessments`.
- `Attempt.cshtml`: «تحميل التقرير» with Lucide `download`, a plain link in the same tab. Disabled + tooltip while grading is incomplete (unchanged).
- **Deleted:** `Views/AssessmentResults/Report.cshtml`, `Views/Shared/_PrintLayout.cshtml`, `wwwroot/css/print-report.css`; the `AutoPrint`/CSS-class bits of `AssessmentReportViewModel` (`ReportSectionRow.Tone` is now an `AssessmentBandTone`).
  - resx: removed «طباعة / حفظ PDF», «رجوع», «تحميل / طباعة التقرير» and the pending sentence; added «تحميل التقرير».

**Files:** `Services/AssessmentReportBuilder.cs` (new), `Services/AssessmentReportPdfService.cs` (new), `Services/CompanyLogoService.cs`, `Services/ScoreRing.cs`, `Services/AuditPdfService.cs` (license line removed), `Models/AssessmentReportViewModel.cs`, `Controllers/AssessmentResultsController.cs`, `Views/AssessmentResults/Attempt.cshtml`, `Program.cs`, `Resources/SharedResource.en.resx`.

**Build:** `dotnet build` 0 warnings / 0 errors.

**Verified** (app on :5199 against `BranchAuditDb_V2Test`, QM login):
- Released attempt #1 → 200 `application/pdf`. `Content-Disposition` `filename*` decodes to `تقييم صلاح كابو2 2026-10-02.pdf` (exam date, downloaded on 10-03). 1 page, MediaBox 595×842 (A4).
- AwaitingGrading #2 → 302 to `Attempt/2`. 999999 → 404. Anonymous → 302 to Login. The attempt page shows the `download` button.
- Rendered to PNG with `Windows.Data.Pdf`: matches the mockup layout. Arabic shaping and RTL are correct, "1/4", "25" and `ASM-2026-0001` read left-to-right, the logo is next to the company name, the watermark (admin image + rotated text) is visible, and the signature reads «مسئول التدريب — …». The English UI PDF is mirrored left-to-right.

**Not verified:**
- BranchManager → 403 on a live request (no BM password on the test DB). The class policy is unchanged.
- A real attempt with 5+ sections, a red-line failure or a grader comment (the test DB has 1 section). `ScaleToFit` is untested with overflowing content.
- Clicking the button in a real browser (curl only).
