using System.Globalization;
using BranchAudit.Application.Calibrations;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1 — replaces the per-branch Google Sheet.
/// Index: a caller whose scope is ONE branch (branch manager) gets that branch's page
/// (docs/design/coffee-calibration/branch-manager.png); a wider scope (QualityManager) gets the network page
/// (quality-manager.png), and ?branchId= opens a branch page read-only. Scope = IBranchAccessService, always checked
/// server-side (a branch outside it → 403).
/// Create/Edit (SubmitCalibrations): one session per branch + business date + shift, one entry per recipe. The
/// server recomputes ratio, roast age, failing/warning fields and the suggestion with ICalibrationEvaluator (the
/// page's JS only mirrors it). Only TODAY's sessions (AppClock.Today) can be edited; past days are locked for
/// everyone (POST → 403).
/// Extension points left for later phases (NOT built): ticket on failed entries, high-waste notifications, warehouse
/// waste hand-over, Excel export.
/// </summary>
[Authorize(Policy = Policies.ViewCalibrations)]
public class CalibrationsController : Controller
{
    private static readonly string[] Filters = { "all", "fail", "espresso", "filter" };

    private readonly IApplicationDbContext _context;
    private readonly IBranchAccessService _branchAccess;
    private readonly ICalibrationStatsService _stats;
    private readonly ICalibrationEvaluator _evaluator;
    private readonly IAuthorizationService _authorization;

    public CalibrationsController(IApplicationDbContext context, IBranchAccessService branchAccess, ICalibrationStatsService stats,
        ICalibrationEvaluator evaluator, IAuthorizationService authorization)
    {
        _context = context;
        _branchAccess = branchAccess;
        _stats = stats;
        _evaluator = evaluator;
        _authorization = authorization;
    }

    // ===================================================================== pages

    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, string? month, string? filter, CancellationToken ct)
    {
        var monthStart = ParseMonth(month);
        var scope = await _branchAccess.GetAccessibleBranchIdsAsync();

        if (branchId is int requested)
        {
            if (!await _branchAccess.CanAccessBranchAsync(requested))
                return Forbid();
            return await BranchPageAsync(requested, monthStart, filter, fromNetwork: scope is null || scope.Count > 1, ct);
        }

        if (scope is { Count: 0 })
            return View("Branch", new CalibrationBranchViewModel { HasBranch = false, Month = monthStart });
        if (scope is { Count: 1 })
            return await BranchPageAsync(scope.First(), monthStart, filter, fromNetwork: false, ct);

        return await NetworkPageAsync(monthStart, ct);
    }

    [Authorize(Policy = Policies.SubmitCalibrations)]
    [HttpGet]
    public async Task<IActionResult> Create(int? branchId, CalibrationShift? shift, CancellationToken ct)
    {
        var resolved = await ResolveSubmitBranchAsync(branchId);
        if (resolved is null)
            return Forbid();

        var vm = new CalibrationFormViewModel { BranchId = resolved.Value, BusinessDate = AppClock.Today };
        await FillFormAsync(vm, null, ct);
        if (vm.LoggedShifts.Count == 3)
        {
            TempData["ToastError"] = UiText.T("الفترات التلاتة اتسجلت النهارده.");
            return RedirectToAction(nameof(Index), new { branchId = resolved });
        }
        vm.Shift = shift is { } s && !vm.LoggedShifts.Contains(s)
            ? s
            : Enum.GetValues<CalibrationShift>().First(x => !vm.LoggedShifts.Contains(x));
        return View("Form", vm);
    }

    [Authorize(Policy = Policies.SubmitCalibrations)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CalibrationFormViewModel input, CancellationToken ct)
    {
        if (!await _branchAccess.CanAccessBranchAsync(input.BranchId))
            return Forbid();

        var today = AppClock.Today;
        var errors = new List<string>();
        ValidateHeader(input, errors);
        if (input.Shift is { } shift && await _context.CalibrationSessions.AnyAsync(s =>
                s.BranchId == input.BranchId && s.BusinessDate == today && s.Shift == shift, ct))
            errors.Add(UiText.T("{0} اتسجلت النهارده بالفعل — افتحها من السجل لو عايز تعدّلها.", CalibrationText.Shift(shift)));

        var session = new CalibrationSession
        {
            BranchId = input.BranchId,
            BusinessDate = today,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = UserId
        };
        if (errors.Count == 0)
            await ApplyEntriesAsync(session, input, errors, ct);

        if (errors.Count > 0)
            return await RedisplayAsync(input, errors, null, ct);

        session.Shift = input.Shift!.Value;
        session.BaristaName = input.BaristaName!.Trim();
        session.WaterTdsPpm = input.WaterTdsPpm!.Value;
        _context.CalibrationSessions.Add(session);
        try
        {
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            // The unique (BranchId, BusinessDate, Shift) index — someone saved the same shift a moment ago.
            return await RedisplayAsync(input, new List<string> { UiText.T("{0} اتسجلت النهارده بالفعل — افتحها من السجل لو عايز تعدّلها.", CalibrationText.Shift(session.Shift)) }, null, ct);
        }

        TempData["ToastSuccess"] = UiText.T("تم حفظ معايرة {0} ({1}).", CalibrationText.Shift(session.Shift), TypesCount(session.Entries.Count));
        return RedirectToAction(nameof(Index), new { branchId = session.BranchId });
    }

    [Authorize(Policy = Policies.SubmitCalibrations)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var session = await _context.CalibrationSessions.Include(s => s.Entries).FirstOrDefaultAsync(s => s.Id == id, ct);
        if (session is null)
            return NotFound();
        if (!await _branchAccess.CanAccessBranchAsync(session.BranchId))
            return Forbid();
        if (session.BusinessDate != AppClock.Today)
        {
            TempData["ToastError"] = UiText.T("الأيام اللي فاتت مقفولة للتعديل.");
            return RedirectToAction(nameof(Index), new { branchId = session.BranchId });
        }

        var vm = new CalibrationFormViewModel
        {
            SessionId = session.Id,
            BranchId = session.BranchId,
            BusinessDate = session.BusinessDate,
            Shift = session.Shift,
            BaristaName = session.BaristaName,
            WaterTdsPpm = session.WaterTdsPpm
        };
        await FillFormAsync(vm, session, ct);
        return View("Form", vm);
    }

    [Authorize(Policy = Policies.SubmitCalibrations)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(CalibrationFormViewModel input, CancellationToken ct)
    {
        if (input.SessionId is null)
            return NotFound();
        var session = await _context.CalibrationSessions.Include(s => s.Entries).FirstOrDefaultAsync(s => s.Id == input.SessionId.Value, ct);
        if (session is null)
            return NotFound();
        // Lock + scope are enforced here, not only by hiding the button: any past day → 403 for everyone.
        if (!await _branchAccess.CanAccessBranchAsync(session.BranchId) || session.BusinessDate != AppClock.Today)
            return Forbid();

        input.BranchId = session.BranchId;
        input.Shift = session.Shift; // the shift of a saved session never changes
        var errors = new List<string>();
        ValidateHeader(input, errors);
        if (errors.Count == 0)
        {
            session.WaterTdsPpm = input.WaterTdsPpm!.Value; // entries are judged against the new water value
            await ApplyEntriesAsync(session, input, errors, ct);
        }
        if (errors.Count > 0)
        {
            return await RedisplayAsync(input, errors, session, ct);
        }

        session.BaristaName = input.BaristaName!.Trim();
        session.UpdatedAt = DateTime.UtcNow;
        session.UpdatedBy = UserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حفظ تعديلات {0}.", CalibrationText.Shift(session.Shift));
        return RedirectToAction(nameof(Index), new { branchId = session.BranchId });
    }

    // ===================================================================== branch / network pages

    private async Task<IActionResult> BranchPageAsync(int branchId, DateOnly monthStart, string? filter, bool fromNetwork, CancellationToken ct)
    {
        var branch = await _context.Branches.Where(b => b.Id == branchId).Select(b => new { b.Id, b.Name, b.NameEn }).FirstOrDefaultAsync(ct);
        if (branch is null)
            return NotFound();

        filter = Filters.Contains(filter) ? filter! : "all";
        var today = AppClock.Today;
        var canSubmit = await HoldsAsync(Policies.SubmitCalibrations);
        var todayShifts = await _stats.TodayShiftsAsync(branchId, ct);
        var recipes = await RecipeRowsAsync(ct);

        var vm = new CalibrationBranchViewModel
        {
            BranchId = branch.Id,
            BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
            Month = monthStart,
            IsCurrentMonth = monthStart == CalibrationStatsService.MonthStart(today),
            Filter = filter,
            FromNetwork = fromNetwork,
            CanSubmit = canSubmit,
            TodayShifts = todayShifts,
            NextShift = Enum.GetValues<CalibrationShift>().Where(s => !todayShifts.Contains(s)).Cast<CalibrationShift?>().FirstOrDefault(),
            Stats = await _stats.BranchMonthAsync(branchId, monthStart, ct) ?? new CalibrationMonthStats(),
            Options = _stats.Options,
            EspressoRecipes = recipes.Where(r => r.Category == CoffeeCategory.Espresso).ToList(),
            FilterRecipes = recipes.Where(r => r.Category == CoffeeCategory.Filter).ToList(),
            Sessions = await SessionLogAsync(branchId, monthStart, filter, canSubmit, ct)
        };
        return View("Branch", vm);
    }

    private async Task<IActionResult> NetworkPageAsync(DateOnly monthStart, CancellationToken ct)
    {
        var options = _stats.Options;
        var rows = await _stats.NetworkAsync(monthStart, ct);
        var vm = new CalibrationNetworkViewModel
        {
            Month = monthStart,
            IsCurrentMonth = monthStart == CalibrationStatsService.MonthStart(AppClock.Today),
            Options = options,
            Rows = rows,
            BeanWaste = await _stats.WasteByBeanAsync(monthStart, ct),
            CanManageRecipes = await HoldsAsync(Policies.ManageCoffeeRecipes)
        };

        // Alerts: no session today (current month only), entries over HighWasteGrams this month, water out of range.
        if (vm.IsCurrentMonth)
            foreach (var r in rows.Where(r => r.TodayShifts.Count == 0))
                vm.Alerts.Add(new CalibrationAlert { Kind = "no-session", Title = UiText.T("ما سجلوش أي معايرة النهارده"), Detail = r.BranchName, BranchId = r.BranchId });

        var ids = rows.Select(r => r.BranchId).ToHashSet();
        var names = rows.ToDictionary(r => r.BranchId, r => r.BranchName);
        var monthEnd = monthStart.AddMonths(1);
        var highWaste = await _context.CalibrationEntries
            .Where(e => e.WasteGrams > options.HighWasteGrams && e.Session.BusinessDate >= monthStart && e.Session.BusinessDate < monthEnd
                        && ids.Contains(e.Session.BranchId))
            .OrderByDescending(e => e.Session.BusinessDate).ThenByDescending(e => e.WasteGrams)
            .Select(e => new { e.Session.BranchId, e.Session.BusinessDate, e.Session.Shift, e.Session.BaristaName, e.WasteGrams, e.Recipe.Bean.NameAr, e.Recipe.Bean.NameEn })
            .Take(20)
            .ToListAsync(ct);
        foreach (var h in highWaste)
            vm.Alerts.Add(new CalibrationAlert
            {
                Kind = "high-waste",
                Title = UiText.T("هدر {0} جم في معايرة واحدة", CalibrationText.Grams(h.WasteGrams)),
                Detail = $"{names[h.BranchId]} · {DayMonth(h.BusinessDate)} · {CalibrationText.ShiftShort(h.Shift)} · {UiLanguage.Pick(h.NameAr, h.NameEn)} · {UiText.T("الباريستا {0}", h.BaristaName)}",
                BranchId = h.BranchId
            });

        var tdsOut = await _context.CalibrationSessions
            .Where(s => (s.WaterTdsPpm < options.WaterTdsMinPpm || s.WaterTdsPpm > options.WaterTdsMaxPpm)
                        && s.BusinessDate >= monthStart && s.BusinessDate < monthEnd && ids.Contains(s.BranchId))
            .OrderByDescending(s => s.BusinessDate)
            .Select(s => new { s.BranchId, s.BusinessDate, s.Shift, s.WaterTdsPpm })
            .Take(20)
            .ToListAsync(ct);
        foreach (var t in tdsOut)
            vm.Alerts.Add(new CalibrationAlert
            {
                Kind = "water-tds",
                Title = t.WaterTdsPpm > options.WaterTdsMaxPpm
                    ? UiText.T("أملاح المية عالية ({0} PPM)", CalibrationText.Num(t.WaterTdsPpm))
                    : UiText.T("أملاح المية واطية ({0} PPM)", CalibrationText.Num(t.WaterTdsPpm)),
                Detail = $"{names[t.BranchId]} · {DayMonth(t.BusinessDate)} · {CalibrationText.ShiftShort(t.Shift)} · {UiText.T("راجع الفلتر")}",
                BranchId = t.BranchId
            });

        return View("Network", vm);
    }

    private async Task<List<CoffeeRecipeRow>> RecipeRowsAsync(CancellationToken ct) =>
        (await _context.CoffeeRecipes
            .Where(r => r.IsActive)
            .OrderBy(r => r.Bean.NameAr).ThenBy(r => r.Method)
            .Select(r => new { r, r.Bean.NameAr, r.Bean.NameEn })
            .ToListAsync(ct))
        .Select(x => new CoffeeRecipeRow
        {
            Id = x.r.Id,
            BeanName = UiLanguage.Pick(x.NameAr, x.NameEn),
            Category = x.r.Category,
            Method = x.r.Method,
            TargetRatio = x.r.TargetRatio,
            WaterTempC = x.r.WaterTempC,
            GrindSetting = x.r.GrindSetting,
            DoseGrams = x.r.DoseGrams,
            YieldGrams = x.r.YieldGrams,
            MinTimeSeconds = x.r.MinTimeSeconds,
            MaxTimeSeconds = x.r.MaxTimeSeconds,
            MinRestDays = x.r.MinRestDays,
            MaxRestDays = x.r.MaxRestDays,
            IsActive = true
        })
        .ToList();

    private async Task<List<CalibrationSessionView>> SessionLogAsync(int branchId, DateOnly monthStart, string filter, bool canSubmit, CancellationToken ct)
    {
        var monthEnd = monthStart.AddMonths(1);
        var today = AppClock.Today;
        var options = _stats.Options;
        var sessions = await _context.CalibrationSessions
            .Where(s => s.BranchId == branchId && s.BusinessDate >= monthStart && s.BusinessDate < monthEnd)
            .OrderByDescending(s => s.BusinessDate).ThenByDescending(s => s.Shift)
            .Select(s => new
            {
                s.Id, s.BusinessDate, s.Shift, s.BaristaName, s.WaterTdsPpm,
                Entries = s.Entries.Select(e => new { e, e.Recipe.Bean.NameAr, e.Recipe.Bean.NameEn }).ToList()
            })
            .ToListAsync(ct);

        var result = new List<CalibrationSessionView>();
        foreach (var s in sessions)
        {
            var entries = s.Entries
                .Where(x => filter switch
                {
                    "fail" => x.e.Result == CalibrationResult.Fail,
                    "espresso" => x.e.TargetCategory == CoffeeCategory.Espresso,
                    "filter" => x.e.TargetCategory == CoffeeCategory.Filter,
                    _ => true
                })
                .OrderBy(x => x.e.TargetCategory).ThenBy(x => x.NameAr)
                .Select(x =>
                {
                    var e = x.e;
                    // Failing/warning fields = what was stored; the hint + roast text are display-only, re-derived from the snapshot.
                    var eval = _evaluator.Evaluate(new CalibrationInput(e.DoseGrams, e.YieldGrams, e.WaterTempC, e.TimeSeconds, e.RoastAgeDays,
                        s.WaterTdsPpm, RecipeTargets.FromSnapshot(e)));
                    return new CalibrationEntryView
                    {
                        BeanName = UiLanguage.Pick(x.NameAr, x.NameEn),
                        Category = e.TargetCategory,
                        Method = e.TargetMethod,
                        RoastDate = e.RoastDate,
                        RoastAgeDays = e.RoastAgeDays,
                        WaterTempC = e.WaterTempC,
                        GrindSize = e.GrindSize,
                        DoseGrams = e.DoseGrams,
                        TimeSeconds = e.TimeSeconds,
                        YieldGrams = e.YieldGrams,
                        Ratio = e.Ratio,
                        WasteGrams = e.WasteGrams,
                        Result = e.Result,
                        SuggestedResult = e.SuggestedResult,
                        ResultOverridden = e.ResultOverridden,
                        OverrideNote = e.OverrideNote,
                        Failing = CalibrationFields.Split(e.OutOfRangeFields),
                        Warnings = CalibrationFields.Split(e.WarningFields),
                        Hint = CalibrationFields.Split(e.OutOfRangeFields).Count > 0 ? CalibrationText.Hint(eval.Hint) : null,
                        RoastWarning = CalibrationText.RoastWarning(eval.RoastWarning)
                    };
                })
                .ToList();
            if (entries.Count == 0)
                continue;

            result.Add(new CalibrationSessionView
            {
                Id = s.Id,
                BusinessDate = s.BusinessDate,
                Shift = s.Shift,
                BaristaName = s.BaristaName,
                WaterTdsPpm = s.WaterTdsPpm,
                WaterTdsOut = s.WaterTdsPpm < options.WaterTdsMinPpm || s.WaterTdsPpm > options.WaterTdsMaxPpm,
                CanEdit = canSubmit && s.BusinessDate == today,
                Entries = entries
            });
        }
        return result;
    }

    // ===================================================================== form helpers

    /// <summary>The branch a Create may log for: the requested one (must be in scope), else the caller's only branch.</summary>
    private async Task<int?> ResolveSubmitBranchAsync(int? branchId)
    {
        if (branchId is int requested)
            return await _branchAccess.CanAccessBranchAsync(requested) ? requested : null;
        var scope = await _branchAccess.GetAccessibleBranchIdsAsync();
        return scope is { Count: 1 } ? scope.First() : null;
    }

    private async Task FillFormAsync(CalibrationFormViewModel vm, CalibrationSession? session, CancellationToken ct)
    {
        vm.Options = _stats.Options;
        vm.BranchName = await _context.Branches.Where(b => b.Id == vm.BranchId)
            .Select(b => UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name).FirstOrDefaultAsync(ct) ?? string.Empty;
        vm.LoggedShifts = (await _context.CalibrationSessions
            .Where(s => s.BranchId == vm.BranchId && s.BusinessDate == vm.BusinessDate && s.Id != (vm.SessionId ?? 0))
            .Select(s => s.Shift).ToListAsync(ct)).ToHashSet();

        // Active recipes + any (now inactive) recipe this session already used.
        var usedIds = session?.Entries.Select(e => e.CoffeeRecipeId).ToHashSet() ?? new HashSet<int>();
        var recipes = await _context.CoffeeRecipes
            .Where(r => r.IsActive || usedIds.Contains(r.Id))
            .OrderBy(r => r.Category).ThenBy(r => r.Bean.NameAr).ThenBy(r => r.Method)
            .Select(r => new { r, r.Bean.NameAr, r.Bean.NameEn })
            .ToListAsync(ct);

        vm.Recipes = recipes.Select(x =>
        {
            // On Edit the targets shown are the entry's snapshot, so the hints match what will be judged.
            var snap = session?.Entries.FirstOrDefault(e => e.CoffeeRecipeId == x.r.Id);
            var t = snap is not null ? RecipeTargets.FromSnapshot(snap) : RecipeTargets.From(x.r);
            var bean = UiLanguage.Pick(x.NameAr, x.NameEn);
            return new CalibrationRecipeOption
            {
                Id = x.r.Id,
                BeanName = bean,
                Label = $"{bean} · {CalibrationText.Method(x.r.Method)}",
                Category = x.r.Category,
                Method = x.r.Method,
                Dose = t.DoseGrams,
                Yield = t.YieldGrams,
                Ratio = t.Ratio,
                Temp = t.WaterTempC,
                Grind = snap?.TargetGrindSetting ?? x.r.GrindSetting,
                DoseTol = t.DoseToleranceGrams,
                YieldTol = t.YieldToleranceGrams,
                TempTol = t.TempToleranceC,
                MinTime = t.MinTimeSeconds,
                MaxTime = t.MaxTimeSeconds,
                MinRest = t.MinRestDays,
                MaxRest = t.MaxRestDays
            };
        }).ToList();

        // One input row per recipe (hidden until its chip is selected) — keeps posted indexes stable.
        var posted = vm.Entries.GroupBy(e => e.CoffeeRecipeId).ToDictionary(g => g.Key, g => g.First());
        vm.Entries = vm.Recipes.Select(r =>
        {
            if (posted.TryGetValue(r.Id, out var p))
                return p;
            var e = session?.Entries.FirstOrDefault(x => x.CoffeeRecipeId == r.Id);
            return e is null
                ? new CalibrationEntryInput { CoffeeRecipeId = r.Id, GrindSize = r.Grind }
                : new CalibrationEntryInput
                {
                    CoffeeRecipeId = r.Id,
                    Selected = true,
                    RoastDate = e.RoastDate,
                    WaterTempC = e.WaterTempC,
                    GrindSize = e.GrindSize,
                    DoseGrams = e.DoseGrams,
                    Time = CalibrationText.Time(e.TimeSeconds),
                    YieldGrams = e.YieldGrams,
                    WasteGrams = e.WasteGrams,
                    Result = e.Result,
                    OverrideNote = e.OverrideNote
                };
        }).ToList();
    }

    private async Task<IActionResult> RedisplayAsync(CalibrationFormViewModel input, List<string> errors, CalibrationSession? session, CancellationToken ct)
    {
        input.ErrorMessages = errors;
        input.BusinessDate = session?.BusinessDate ?? AppClock.Today;
        await FillFormAsync(input, session, ct);
        return View("Form", input);
    }

    private static void ValidateHeader(CalibrationFormViewModel input, List<string> errors)
    {
        if (input.Shift is not { } shift || !Enum.IsDefined(shift))
            errors.Add(UiText.T("اختار الفترة."));
        if (string.IsNullOrWhiteSpace(input.BaristaName))
            errors.Add(UiText.T("اكتب اسم الباريستا."));
        else if (input.BaristaName.Trim().Length > 100)
            errors.Add(UiText.T("اسم الباريستا طويل جدًا."));
        if (input.WaterTdsPpm is not (>= 0 and <= 1000))
            errors.Add(UiText.T("أملاح المية لازم تكون بين 0 و 1000 PPM."));
    }

    /// <summary>
    /// Validates the selected rows and writes them onto the session: updates the entries of recipes already in it,
    /// adds new ones, removes deselected ones. Every computed value comes from ICalibrationEvaluator; the recipe targets
    /// are snapshotted on a NEW entry only (an edited entry keeps the targets it was first judged against).
    /// </summary>
    private async Task ApplyEntriesAsync(CalibrationSession session, CalibrationFormViewModel input, List<string> errors, CancellationToken ct)
    {
        var selected = input.Entries.Where(e => e.Selected).ToList();
        if (selected.Count == 0)
        {
            errors.Add(UiText.T("اختار نوع بن واحد على الأقل."));
            return;
        }
        if (selected.Select(e => e.CoffeeRecipeId).Distinct().Count() != selected.Count)
        {
            errors.Add(UiText.T("نفس الوصفة متكررة."));
            return;
        }

        var ids = selected.Select(e => e.CoffeeRecipeId).ToList();
        var usedIds = session.Entries.Select(e => e.CoffeeRecipeId).ToHashSet();
        var recipes = await _context.CoffeeRecipes.Include(r => r.Bean)
            .Where(r => ids.Contains(r.Id) && (r.IsActive || usedIds.Contains(r.Id)))
            .ToDictionaryAsync(r => r.Id, ct);

        var businessDate = session.BusinessDate;
        var tds = input.WaterTdsPpm!.Value;
        var planned = new List<(CalibrationEntryInput Input, CoffeeRecipe Recipe, int Seconds)>();
        foreach (var e in selected)
        {
            if (!recipes.TryGetValue(e.CoffeeRecipeId, out var recipe))
            {
                errors.Add(UiText.T("وصفة غير متاحة."));
                continue;
            }
            var name = $"{UiLanguage.Pick(recipe.Bean.NameAr, recipe.Bean.NameEn)} · {CalibrationText.Method(recipe.Method)}";
            var before = errors.Count;
            if (e.RoastDate is not { } roast)
                errors.Add(UiText.T("{0}: اكتب تاريخ التحميص.", name));
            else if (roast > businessDate)
                errors.Add(UiText.T("{0}: تاريخ التحميص مينفعش يكون في المستقبل.", name));
            if (e.WaterTempC is not (>= 80 and <= 100))
                errors.Add(UiText.T("{0}: حرارة المية لازم تكون بين 80 و 100 °م.", name));
            if (string.IsNullOrWhiteSpace(e.GrindSize))
                errors.Add(UiText.T("{0}: اكتب رقم الطحنة.", name));
            else if (e.GrindSize.Trim().Length > 50)
                errors.Add(UiText.T("{0}: رقم الطحنة طويل جدًا.", name));
            if (e.DoseGrams is not (>= 5 and <= 40))
                errors.Add(UiText.T("{0}: الجرعة لازم تكون بين 5 و 40 جم.", name));
            var seconds = ParseSeconds(e.Time);
            if (seconds is not (>= 5 and <= 600))
                errors.Add(UiText.T("{0}: الوقت لازم يكون بين 5 و 600 ثانية (مثلاً 27 أو 3:05).", name));
            if (e.YieldGrams is not (>= 10 and <= 600))
                errors.Add(UiText.T("{0}: المستخلص لازم يكون بين 10 و 600 جم.", name));
            if (e.WasteGrams is not (>= 0 and <= 2000))
                errors.Add(UiText.T("{0}: الهدر لازم يكون بين 0 و 2000 جم.", name));
            if (e.Result is { } r && !Enum.IsDefined(r))
                errors.Add(UiText.T("{0}: النتيجة غير صحيحة.", name));
            if (e.OverrideNote is { Length: > 500 })
                errors.Add(UiText.T("{0}: الملاحظة طويلة جدًا.", name));
            if (errors.Count == before)
                planned.Add((e, recipe, seconds!.Value));
        }
        if (errors.Count > 0)
            return;

        var built = new List<(CalibrationEntryInput Input, CoffeeRecipe Recipe, CalibrationEntry Entry)>();
        foreach (var (e, recipe, seconds) in planned)
        {
            var entry = session.Entries.FirstOrDefault(x => x.CoffeeRecipeId == recipe.Id);
            var targets = entry is null ? RecipeTargets.From(recipe) : RecipeTargets.FromSnapshot(entry);
            var roastAge = CalibrationEvaluator.RoastAgeDays(businessDate, e.RoastDate!.Value);
            var eval = _evaluator.Evaluate(new CalibrationInput(e.DoseGrams!.Value, e.YieldGrams!.Value, e.WaterTempC!.Value, seconds, roastAge, tds, targets));
            var chosen = e.Result ?? eval.SuggestedResult;
            if (CalibrationEvaluator.OverrideNeedsNote(eval.SuggestedResult, chosen, e.OverrideNote))
            {
                errors.Add(UiText.T("{0}: النظام اقترح «{1}» — لو هتغيّر النتيجة لازم تكتب السبب.",
                    $"{UiLanguage.Pick(recipe.Bean.NameAr, recipe.Bean.NameEn)} · {CalibrationText.Method(recipe.Method)}", CalibrationText.Result(eval.SuggestedResult)));
                continue;
            }

            if (entry is null)
            {
                entry = new CalibrationEntry
                {
                    CoffeeRecipeId = recipe.Id,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = UserId,
                    TargetCategory = recipe.Category,
                    TargetMethod = recipe.Method,
                    TargetDoseGrams = recipe.DoseGrams,
                    TargetYieldGrams = recipe.YieldGrams,
                    TargetRatio = recipe.TargetRatio,
                    TargetWaterTempC = recipe.WaterTempC,
                    TargetGrindSetting = recipe.GrindSetting,
                    DoseToleranceGrams = recipe.DoseToleranceGrams,
                    YieldToleranceGrams = recipe.YieldToleranceGrams,
                    TempToleranceC = recipe.TempToleranceC,
                    TargetMinTimeSeconds = recipe.MinTimeSeconds,
                    TargetMaxTimeSeconds = recipe.MaxTimeSeconds,
                    TargetMinRestDays = recipe.MinRestDays,
                    TargetMaxRestDays = recipe.MaxRestDays
                };
            }
            else
            {
                entry.UpdatedAt = DateTime.UtcNow;
                entry.UpdatedBy = UserId;
            }

            entry.RoastDate = e.RoastDate!.Value;
            entry.RoastAgeDays = roastAge;
            entry.WaterTempC = e.WaterTempC!.Value;
            entry.GrindSize = e.GrindSize!.Trim();
            entry.DoseGrams = e.DoseGrams!.Value;
            entry.TimeSeconds = seconds;
            entry.YieldGrams = e.YieldGrams!.Value;
            entry.Ratio = CalibrationEvaluator.Ratio(entry.YieldGrams, entry.DoseGrams);
            entry.WasteGrams = e.WasteGrams!.Value;
            entry.SuggestedResult = eval.SuggestedResult;
            entry.Result = chosen;
            entry.ResultOverridden = chosen != eval.SuggestedResult;
            entry.OverrideNote = entry.ResultOverridden ? e.OverrideNote!.Trim() : null;
            entry.OutOfRangeFields = CalibrationFields.Join(eval.FailingFields);
            entry.WarningFields = CalibrationFields.Join(eval.WarningFields);
            built.Add((e, recipe, entry));
        }
        if (errors.Count > 0)
            return;

        foreach (var removed in session.Entries.Where(x => !ids.Contains(x.CoffeeRecipeId)).ToList())
        {
            session.Entries.Remove(removed);
            _context.CalibrationEntries.Remove(removed);
        }
        foreach (var (_, _, entry) in built)
            if (!session.Entries.Contains(entry))
                session.Entries.Add(entry);
    }

    // ===================================================================== small helpers

    private string? UserId => User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    private async Task<bool> HoldsAsync(string policy) => (await _authorization.AuthorizeAsync(User, policy)).Succeeded;

    /// <summary>?month=yyyy-MM; anything else (or a future month) → the current business month.</summary>
    private static DateOnly ParseMonth(string? month)
    {
        var current = CalibrationStatsService.MonthStart(AppClock.Today);
        if (month is not null && DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed <= current && parsed.Year >= 2020)
            return parsed;
        return current;
    }

    /// <summary>"27" → 27 s, "3:05" → 185 s; null when unreadable.</summary>
    public static int? ParseSeconds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        text = text.Trim().Replace('٫', ':').Replace(',', ':');
        var parts = text.Split(':');
        if (parts.Length == 1)
            return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : null;
        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sec)
            && m >= 0 && sec is >= 0 and < 60)
            return m * 60 + sec;
        return null;
    }

    private static string DayMonth(DateOnly d) => d.ToString("d MMMM", QmDashboardFormat.DisplayCulture);

    private static string TypesCount(int n) => UiText.T("{0} أنواع", n);
}
