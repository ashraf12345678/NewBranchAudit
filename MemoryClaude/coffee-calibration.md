# Coffee Calibration («معايرة القهوة»)

Replaces each branch's tab of the Google Sheet "Daily Coffee Calibration Log". Read this when touching beans, recipes, calibration sessions/entries, the calibration pages, or the «معايرة القهوة اليوم» card on BranchHome.

## 2026-10-13 — Phase 1 (built, build 0/0, NOT run against a database)

### Request
Move the daily calibration sheet into the app. One shift = one session with several entries (one per bean/recipe). SCA standards, but branches have no refractometer and no sensory scoring: the result stays Pass/Fail. The system suggests it, and the branch manager can override it with a note. Beverage TDS %, extraction yield % and sensory scores are **intentionally not modelled**. Design references (layout and content only; the app theme is kept): `docs/design/coffee-calibration/branch-manager.png`, `quality-manager.png`.

### Model (migration `20261013210302_AddCoffeeCalibration`, `sql/AddCoffeeCalibration.sql`)
- `CoffeeBean` holds `NameAr`, `NameEn` and `IsActive`. Four beans are seeded (Id 1–4): كولومبي, بليند, كيني, إثيوبي.
- `CoffeeRecipe` holds:
  - `CoffeeBeanId`, `Category` (Espresso/Filter) and `Method` (Espresso/V60/Chemex);
  - `DoseGrams`, `YieldGrams` (filter = water grams), `TargetRatio`, `WaterTempC` and `GrindSetting` (text);
  - an optional `MinTimeSeconds`/`MaxTimeSeconds`, and an optional `MinRestDays`/`MaxRestDays` (roast freshness);
  - the tolerances (dose 0.5 g, yield 2 g espresso / 10 g filter, temp 1 °C), plus `IsActive`.

  Six recipes are seeded exactly from the sheet, with no time range or rest window. `TargetRatio` is written as the sheet writes it: 1 decimal under 1:10 and whole numbers from 1:10 up (`CalibrationEvaluator.TargetRatio`: 40/18.5 → 2.2, 350/22 → 16).
- `CalibrationSession` holds `BranchId`, `BusinessDate` (DateOnly, `AppClock.Today`), `Shift`, `BaristaName` (free text — baristas are not users) and `WaterTdsPpm`. `WaterTdsPpm` is the **water** TDS, measured once per session; it is the sheet's "TDS (PPM)" column, shown as «أملاح المية (PPM)». Unique index on (BranchId, BusinessDate, Shift).
- `CalibrationEntry` holds:
  - the session and recipe (unique pair);
  - the measured values: `RoastDate`, `WaterTempC`, `GrindSize`, `DoseGrams`, `TimeSeconds`, `YieldGrams` and `WasteGrams`;
  - the computed values: `RoastAgeDays`, `Ratio` (= Yield/Dose, 2 dp), `SuggestedResult`, `OutOfRangeFields` and `WarningFields`;
  - the result: `Result`, `ResultOverridden` and `OverrideNote`;
  - a **snapshot of the recipe** (`TargetCategory`, `TargetMethod`, `TargetDoseGrams`, `TargetYieldGrams`, `TargetRatio`, `TargetWaterTempC`, `TargetGrindSetting`, the 3 tolerances, the time range and the rest window). This is taken when the entry is first saved; an edited entry keeps the targets it was first judged against.
- `CreatedById`/`UpdatedById` from the request = the BaseEntity `CreatedBy`/`UpdatedBy` columns (user id, nvarchar(450)), the convention every other entity uses.

### Rules — one place each
- **Judging** is done by `Application/Calibrations/CalibrationEvaluator` (`ICalibrationEvaluator`). It is pure; it is registered in `Program.cs` with the options.
  - **Failing:** |dose − target| > tolerance; |yield − target| > tolerance; |temp − target| > tolerance; time outside [min, max] (only when both are set); session water TDS outside [WaterTdsMinPpm, WaterTdsMaxPpm].
  - **Ratio** is flagged whenever dose or yield is (display only).
  - **Warning only:** roast age outside the rest window (both ends set) gives «البن لسه ما ارتاحش» or «البن قديم».
  - **Suggestion:** Fail when any field fails.
  - **Hint (display only, never stored):** yield high or time low gives «سريع / ناقص استخلاص — نعّم الطحنة»; yield low or time high gives «بطيء / زيادة استخلاص — خشّن الطحنة». When the two directions conflict, no hint is shown.
  - **Override:** `OverrideNeedsNote` — a result different from the suggestion needs a note.
- **Live mirror:** `wwwroot/js/coffee-calibration.js` mirrors the evaluator on the form. It is feedback only; the server recomputes everything. **Keep the two in sync.**
- **Rating** = `Application/Calibrations/CalibrationRating` (thresholds from config):
  - **Excellent:** pass rate ≥ ExcellentPassRate AND waste ≤ ExcellentMaxMonthlyWaste.
  - **Good:** (pass rate ≥ ExcellentPassRate AND waste ≤ GoodMaxMonthlyWaste) OR (pass rate ≥ GoodPassRate AND waste ≤ ExcellentMaxMonthlyWaste).
  - **Otherwise:** NeedsAttention.
  - Each entry (bean) counts as one calibration. Pass rate = 0 with no entries, so an empty month = NeedsAttention.
  - Bean waste share levels: ≥ 35% High, ≥ 20% Normal, else Low.
- **Numbers** come from `Services/CalibrationStatsService` (`ICalibrationStatsService`): branch month stats, today's shifts, the network ranking (pass rate desc, then lower waste, then name) and waste by bean. **Always scoped** through `IBranchAccessService`; a branch outside the scope gives null or empty.
- **Labels/formats** come from `Services/CalibrationText`: shifts, method, result, rating + tone class, hint, ratio "1:2.0", time "27" / "3:05".
- **Config:** appsettings `CoffeeCalibration` (`CoffeeCalibrationOptions`): WaterTdsMinPpm 75, WaterTdsMaxPpm 250, WaterTdsTargetPpm 150 (SCA water), HighWasteGrams 100, ExcellentPassRate 0.85, GoodPassRate 0.70, ExcellentMaxMonthlyWaste 100, GoodMaxMonthlyWaste 200.

### Authorization (3 new catalog keys, group `PermissionGroup.Coffee` = «معايرة القهوة»)
| Key | Seeded on | Kind |
|---|---|---|
| `ViewCalibrations` | مدير فرع (Branches), مدير الجودة (All) | Scope; added to `BranchAccessService.BranchDataKeys` |
| `SubmitCalibrations` | مدير فرع (Branches) | Scope; in `BranchDataKeys` |
| `ManageCoffeeRecipes` | مدير الجودة (All) | Flag |

- The policies are registered automatically from the catalog.
- `DbSeeder` tops these keys up on the seeded positions (added to its top-up list), and so does the data step at the end of `sql/AddCoffeeCalibration.sql` (matched by `Positions.LegacyRole`).
- Adding `ViewCalibrations`/`SubmitCalibrations` to `BranchDataKeys` changes no seeded position's branch set, because both are already covered by broader keys.
- The permission cache is in-memory, so **restart the app after running the SQL**.

### Routes and pages
- `Calibrations/Index?branchId=&month=yyyy-MM&filter=all|fail|espresso|filter`:
  - A caller whose scope is one branch gets `Views/Calibrations/Branch.cshtml`.
  - A wider scope gets `Network.cshtml`.
  - `?branchId=` outside the scope returns **403**.
  - An empty scope shows the "no branch" state.
  - A future or invalid month falls back to the current month.
- **Branch page:**
  - the 3 shift chips for today;
  - «تسجيل معايرة», shown only with `SubmitCalibrations` and while a shift is free;
  - 4 KPI cards (pass / fail / pass rate with a marker at ExcellentPassRate / waste with the thresholds);
  - the rating badge;
  - active recipes, espresso and filter side by side;
  - the log grouped by session (rowspan): water TDS shown once and red when out of range; failing cells red, warning cells amber, waste > HighWasteGrams amber; a hint, roast-warning and override-reason line under a row; the «الأيام اللي فاتت مقفولة للتعديل» note; filter tabs; «تعديل» only on today's sessions for a `SubmitCalibrations` holder;
  - previous/next month links.
- **Network page:**
  - KPI cards: branches logged today X/N and sessions today X/(N×3); network pass rate with pass/fail counts; network waste; rating distribution (stacked bar + counts).
  - The ranking table, sorted server-side, with client-side tabs الكل / يحتاج متابعة / ما سجلش النهارده. Rows with no session today are tinted. Clicking a row opens the branch page read-only.
  - «الهدر حسب نوع البن».
  - Alerts, each up to 20: no session today (current month only), entries with WasteGrams > HighWasteGrams this month, and sessions with water TDS out of range this month.
  - «تعديل الوصفات» link for `ManageCoffeeRecipes`.
- **Create** (`SubmitCalibrations`): `Calibrations/Create?branchId=&shift=` (GET) and POST.
  - **Branch:** the requested one (must be in scope), else the caller's only branch, else 403.
  - **Shift:** defaults to the first shift of today not yet logged; logged shifts are disabled; all 3 logged gives a toast and a redirect.
  - **Header fields:** barista and water TDS (hint «المثالي 150 · المقبول 75–250»).
  - **Recipe rows:** chips per active recipe. Each recipe has a row (hidden until selected) so the posted `Entries[i]` indexes stay stable. The row holds roast date, water temp, grind (pre-filled with the recipe's), dose, time ("27" or "3:05"), yield and waste, with the target ± tolerance under each input.
  - **Live feedback:** ratio, roast age, red/amber inputs, hint and suggestion.
  - **Result:** «حسب اقتراح النظام» (empty = take the suggestion) / مقبول / غير مقبول. A different choice shows the note box and makes the note required, client- and server-side.
  - **Footer:** the shift's total waste and the save button «حفظ المعايرة (N أنواع)».
  - **Duplicate shift:** a pre-check returns a friendly error, and the unique index backs it up (`DbUpdateException` gives the same message).
- **Edit** (`SubmitCalibrations`): `Calibrations/Edit/{id}`.
  - **Who:** only the branch in scope, and only when `BusinessDate == AppClock.Today`. A GET for a past day shows a toast and redirects; the POST returns **403**.
  - **Shift:** cannot change.
  - **Entries:** updated in place; new recipes are added (with their snapshot); deselected ones are removed.
- **Recipes:** `CoffeeRecipes/Index|Create|Edit|Update|ToggleActive` (`ManageCoffeeRecipes`).
  - Two sections; time range and rest window show «غير محدد» when null.
  - Validation: espresso method ↔ espresso category; both ends of a range or neither; one active recipe per bean + method.
  - `TargetRatio` is computed from dose/yield. «+ نوع بن جديد» creates a bean.
  - No hard delete.
- **Validation (server):** at least one recipe; dose 5–40 g; yield 10–600 g; time 5–600 s; water temp 80–100 °C; water TDS 0–1000 ppm; waste 0–2000 g; roast date not after the business date.
- **Sidebar:** new group «معايرة القهوة» (one item → plain link, `ViewCalibrations`); «الوصفات القياسية» in «الإدارة» (`ManageCoffeeRecipes`).
- **BranchHome:** `@await Component.InvokeAsync("CoffeeCalibrationToday", new { branchId })` in the side column (`ViewComponents/CoffeeCalibrationTodayViewComponent` + `Views/Shared/Components/CoffeeCalibrationToday/Default.cshtml`). It shows today's 3 shift badges and this month's pass rate, links to `Calibrations/Index`, and renders nothing without `ViewCalibrations`. CSS `.bh-coffee { order: 4; }` in site.css. Nothing else on BranchHome changed (`BranchHomeService` and its view model are untouched).
- **Styles:** `wwwroot/css/coffee-calibration.css` (tokens only, light + dark).

### Decisions
- Multi-bean sessions (the reason for the move): one session per shift, one entry per recipe.
- Recipe snapshot on every entry, so history never changes when a recipe is edited.
- Server-side lock: past days are read-only for everyone (no unlock in phase 1).
- Suggested vs. overridden result: both are stored; an override needs a note; the log shows «اقتراح النظام: …» plus the reason.
- SCA water target 150 ppm, acceptable 75–250 (config).
- No refractometer in branches, so EY % / beverage TDS / sensory scoring are intentionally not modelled.
- Extension points left clean (**NOT built**):
  - ticket on failed entries — the entry has `Result` + `OutOfRangeFields`;
  - high-waste notifications — the network alert query is the place;
  - monthly warehouse waste hand-over / weighing reconciliation;
  - Excel export;
  - machine/grinder tracking;
  - refractometer / EY / sensory scoring.
  - The design's «تسليم الهدر للمستودع» card, «تصدير Excel», «تصدير تقرير الشهر», the week/day tabs and the «المستودع» ranking column were left out on purpose.

### Files
- **New:**
  - `Domain/Enums/CoffeeCalibrationEnums.cs`
  - `Domain/Entities/CoffeeBean.cs`, `CoffeeRecipe.cs`, `CalibrationSession.cs`, `CalibrationEntry.cs`
  - `Application/Calibrations/CoffeeCalibrationOptions.cs`, `CalibrationEvaluator.cs`, `CalibrationRating.cs`
  - `Infrastructure/Persistence/Configurations/CoffeeCalibrationConfigurations.cs`
  - `Infrastructure/Migrations/20261013210302_AddCoffeeCalibration(.Designer).cs`
  - `WebApi/Services/CalibrationStatsService.cs`, `CalibrationText.cs`
  - `WebApi/Controllers/CalibrationsController.cs`, `CoffeeRecipesController.cs`
  - `WebApi/Models/CalibrationViewModels.cs`
  - `WebApi/ViewComponents/CoffeeCalibrationTodayViewComponent.cs`
  - `Views/Calibrations/Branch|Network|Form.cshtml`
  - `Views/CoffeeRecipes/Index|Create|Edit|_RecipeForm.cshtml`
  - `Views/Shared/Components/CoffeeCalibrationToday/Default.cshtml`
  - `wwwroot/css/coffee-calibration.css`, `wwwroot/js/coffee-calibration.js`
  - `sql/AddCoffeeCalibration.sql`
- **Changed:**
  - `Domain/Permissions/PermissionCatalog.cs`
  - `Application/Common/Interfaces/IApplicationDbContext.cs`
  - `Infrastructure/Persistence/ApplicationDbContext.cs`
  - `ApplicationDbContextModelSnapshot.cs`
  - `WebApi/Authorization/Policies.cs`
  - `Program.cs`, `appsettings.json`
  - `Services/BranchAccessService.cs`, `Services/SidebarNavigation.cs`
  - `Persistence/DbSeeder.cs`
  - `Views/Dashboard/BranchHome.cshtml`
  - `wwwroot/css/site.css`
  - `Resources/SharedResource.en.resx` (+208 keys)

### Build / verification status
- **Build:** `dotnet build` of WebApi gives 0 errors and 0 code warnings. The only warnings are the existing ImageSharp NuGet advisories. It was built into a scratch output dir because a running instance (PID 3260) locked `bin/`.
- **Model:** `has-pending-model-changes` reports no changes after the migration. The migration was read: 4 new tables + seed only.
- **Logic:** the evaluator and rating rules were exercised by a throwaway console against `BranchAudit.Application`, with 26 checks, all passing. They cover every failing rule, the 0.5 g tolerance edge, a null time range not being judged, roast age as warning only, both hint directions, water TDS edges, override-note requirement, ratio/target ratio, all rating branches and the share levels. **No test project exists**, so these are not checked in.
- **NOT verified:** the SQL has not been applied anywhere; the app was not run; no page was opened and no form was posted; the JS mirror never executed; the CSS was not seen in a browser.

### Smoke-test checklist
1. QM edits a recipe and sets a time range and rest window.
2. BM logs a session with 3 beans, one out of range → suggested Fail with the right hint.
3. Overriding the result without a note is rejected.
4. The same shift can't be logged twice.
5. A past-day Edit POST returns 403.
6. BM cannot open another branch's page via `?branchId` (403).
7. QM ranking is sorted by pass rate (tie → lower waste) and the ratings match the rule.
