using BranchAudit.Application.Calibrations;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-13: Coffee Calibration — «الوصفات القياسية» (sidebar «الإدارة»). Policies.ManageCoffeeRecipes (QualityManager).
/// List in two sections (إسبريسو / فلتر) + add / edit / activate-deactivate. No hard delete: calibration entries keep
/// their recipe, and every entry carries its own snapshot of the targets, so editing here never rewrites history.
/// A new bean can be added from the recipe form (beans have no screen of their own in phase 1).
/// </summary>
[Authorize(Policy = Policies.ManageCoffeeRecipes)]
public class CoffeeRecipesController : Controller
{
    private readonly IApplicationDbContext _context;

    public CoffeeRecipesController(IApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var rows = (await _context.CoffeeRecipes
                .OrderByDescending(r => r.IsActive).ThenBy(r => r.Bean.NameAr).ThenBy(r => r.Method)
                .Select(r => new
                {
                    Row = new CoffeeRecipeRow
                    {
                        Id = r.Id,
                        Category = r.Category,
                        Method = r.Method,
                        TargetRatio = r.TargetRatio,
                        WaterTempC = r.WaterTempC,
                        GrindSetting = r.GrindSetting,
                        DoseGrams = r.DoseGrams,
                        YieldGrams = r.YieldGrams,
                        MinTimeSeconds = r.MinTimeSeconds,
                        MaxTimeSeconds = r.MaxTimeSeconds,
                        MinRestDays = r.MinRestDays,
                        MaxRestDays = r.MaxRestDays,
                        DoseToleranceGrams = r.DoseToleranceGrams,
                        YieldToleranceGrams = r.YieldToleranceGrams,
                        TempToleranceC = r.TempToleranceC,
                        IsActive = r.IsActive,
                        EntryCount = _context.CalibrationEntries.Count(e => e.CoffeeRecipeId == r.Id)
                    },
                    r.Bean.NameAr,
                    r.Bean.NameEn
                })
                .ToListAsync())
            .Select(x => { x.Row.BeanName = UiLanguage.Pick(x.NameAr, x.NameEn); return x.Row; })
            .ToList();

        return View(new CoffeeRecipesIndexViewModel
        {
            Espresso = rows.Where(r => r.Category == CoffeeCategory.Espresso).ToList(),
            Filter = rows.Where(r => r.Category == CoffeeCategory.Filter).ToList()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(CoffeeCategory category = CoffeeCategory.Espresso)
    {
        var vm = new CoffeeRecipeFormViewModel
        {
            Category = category,
            Method = category == CoffeeCategory.Espresso ? BrewMethod.Espresso : BrewMethod.V60,
            YieldToleranceGrams = category == CoffeeCategory.Espresso ? 2.0m : 10.0m
        };
        await FillBeansAsync(vm);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CoffeeRecipeFormViewModel input)
    {
        var errors = await ValidateAsync(input);
        if (errors.Count > 0)
        {
            input.ErrorMessages = errors;
            await FillBeansAsync(input);
            return View(input);
        }

        var recipe = new CoffeeRecipe { CreatedAt = DateTime.UtcNow, CreatedBy = UserId };
        Apply(recipe, input);
        _context.CoffeeRecipes.Add(recipe);
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تمت إضافة الوصفة.");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var r = await _context.CoffeeRecipes.FirstOrDefaultAsync(x => x.Id == id);
        if (r is null)
            return NotFound();

        var vm = new CoffeeRecipeFormViewModel
        {
            Id = r.Id,
            CoffeeBeanId = r.CoffeeBeanId,
            Category = r.Category,
            Method = r.Method,
            DoseGrams = r.DoseGrams,
            YieldGrams = r.YieldGrams,
            WaterTempC = r.WaterTempC,
            GrindSetting = r.GrindSetting,
            MinTimeSeconds = r.MinTimeSeconds,
            MaxTimeSeconds = r.MaxTimeSeconds,
            DoseToleranceGrams = r.DoseToleranceGrams,
            YieldToleranceGrams = r.YieldToleranceGrams,
            TempToleranceC = r.TempToleranceC,
            MinRestDays = r.MinRestDays,
            MaxRestDays = r.MaxRestDays,
            IsActive = r.IsActive
        };
        await FillBeansAsync(vm);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(CoffeeRecipeFormViewModel input)
    {
        if (input.Id is null)
            return NotFound();
        var recipe = await _context.CoffeeRecipes.FirstOrDefaultAsync(r => r.Id == input.Id.Value);
        if (recipe is null)
            return NotFound();

        var errors = await ValidateAsync(input);
        if (errors.Count > 0)
        {
            input.ErrorMessages = errors;
            await FillBeansAsync(input);
            return View(nameof(Edit), input);
        }

        Apply(recipe, input);
        recipe.UpdatedAt = DateTime.UtcNow;
        recipe.UpdatedBy = UserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حفظ الوصفة.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Soft on/off — an inactive recipe disappears from the calibration form, old entries keep it.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var recipe = await _context.CoffeeRecipes.FirstOrDefaultAsync(r => r.Id == id);
        if (recipe is null)
        {
            TempData["ToastError"] = UiText.T("الوصفة مش موجودة.");
            return RedirectToAction(nameof(Index));
        }

        recipe.IsActive = !recipe.IsActive;
        recipe.UpdatedAt = DateTime.UtcNow;
        recipe.UpdatedBy = UserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = recipe.IsActive ? UiText.T("تم تفعيل الوصفة.") : UiText.T("تم إيقاف الوصفة.");
        return RedirectToAction(nameof(Index));
    }

    private string? UserId => User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    private async Task FillBeansAsync(CoffeeRecipeFormViewModel vm) =>
        vm.Beans = (await _context.CoffeeBeans
                .Where(b => b.IsActive || b.Id == vm.CoffeeBeanId)
                .OrderBy(b => b.NameAr)
                .Select(b => new { b.Id, b.NameAr, b.NameEn })
                .ToListAsync())
            .Select(b => new CoffeeBeanOption { Id = b.Id, Name = UiLanguage.Pick(b.NameAr, b.NameEn) })
            .ToList();

    private void Apply(CoffeeRecipe recipe, CoffeeRecipeFormViewModel input)
    {
        if (input.CoffeeBeanId == 0)
        {
            var bean = new CoffeeBean
            {
                NameAr = input.NewBeanNameAr!.Trim(),
                NameEn = string.IsNullOrWhiteSpace(input.NewBeanNameEn) ? input.NewBeanNameAr!.Trim() : input.NewBeanNameEn.Trim(),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = UserId
            };
            _context.CoffeeBeans.Add(bean);
            recipe.Bean = bean;
        }
        else
        {
            recipe.CoffeeBeanId = input.CoffeeBeanId;
        }

        recipe.Category = input.Category;
        recipe.Method = input.Method;
        recipe.DoseGrams = input.DoseGrams!.Value;
        recipe.YieldGrams = input.YieldGrams!.Value;
        recipe.TargetRatio = CalibrationEvaluator.TargetRatio(recipe.DoseGrams, recipe.YieldGrams);
        recipe.WaterTempC = input.WaterTempC!.Value;
        recipe.GrindSetting = input.GrindSetting.Trim();
        recipe.MinTimeSeconds = input.MinTimeSeconds;
        recipe.MaxTimeSeconds = input.MaxTimeSeconds;
        recipe.DoseToleranceGrams = input.DoseToleranceGrams;
        recipe.YieldToleranceGrams = input.YieldToleranceGrams;
        recipe.TempToleranceC = input.TempToleranceC;
        recipe.MinRestDays = input.MinRestDays;
        recipe.MaxRestDays = input.MaxRestDays;
        recipe.IsActive = input.IsActive;
    }

    private async Task<List<string>> ValidateAsync(CoffeeRecipeFormViewModel input)
    {
        var errors = new List<string>();

        if (input.CoffeeBeanId == 0)
        {
            if (string.IsNullOrWhiteSpace(input.NewBeanNameAr))
                errors.Add(UiText.T("اختار نوع البن أو اكتب اسم نوع جديد."));
            else if (input.NewBeanNameAr.Trim().Length > 100 || input.NewBeanNameEn is { Length: > 100 })
                errors.Add(UiText.T("اسم نوع البن طويل جدًا."));
            else if (await _context.CoffeeBeans.AnyAsync(b => b.NameAr == input.NewBeanNameAr.Trim()))
                errors.Add(UiText.T("فيه نوع بن بنفس الاسم — اختاره من القائمة."));
        }
        else if (!await _context.CoffeeBeans.AnyAsync(b => b.Id == input.CoffeeBeanId))
        {
            errors.Add(UiText.T("نوع البن غير موجود."));
        }

        if (!Enum.IsDefined(input.Category) || !Enum.IsDefined(input.Method))
            errors.Add(UiText.T("النوع أو الطريقة غير صحيحة."));
        else if ((input.Category == CoffeeCategory.Espresso) != (input.Method == BrewMethod.Espresso))
            errors.Add(UiText.T("طريقة الإسبريسو للإسبريسو بس، وV60 / Chemex للفلتر بس."));

        if (input.DoseGrams is not (>= 5 and <= 40))
            errors.Add(UiText.T("الجرعة لازم تكون بين 5 و 40 جم."));
        if (input.YieldGrams is not (>= 10 and <= 600))
            errors.Add(UiText.T("المستخلص / المية لازم يكون بين 10 و 600 جم."));
        if (input.WaterTempC is not (>= 80 and <= 100))
            errors.Add(UiText.T("حرارة المية لازم تكون بين 80 و 100 °م."));
        if (string.IsNullOrWhiteSpace(input.GrindSetting))
            errors.Add(UiText.T("لازم تكتب رقم أو درجة الطحن."));
        else if (input.GrindSetting.Trim().Length > 50)
            errors.Add(UiText.T("درجة الطحن طويلة جدًا."));

        if (input.MinTimeSeconds.HasValue != input.MaxTimeSeconds.HasValue)
            errors.Add(UiText.T("مدى الوقت محتاج الحد الأدنى والأقصى مع بعض، أو سيبهم فاضيين."));
        else if (input.MinTimeSeconds is int minT && input.MaxTimeSeconds is int maxT && (minT < 5 || maxT > 600 || minT > maxT))
            errors.Add(UiText.T("مدى الوقت لازم يكون بين 5 و 600 ثانية والأدنى أقل من الأقصى."));

        if (input.MinRestDays.HasValue != input.MaxRestDays.HasValue)
            errors.Add(UiText.T("فترة راحة البن محتاجة الحد الأدنى والأقصى مع بعض، أو سيبهم فاضيين."));
        else if (input.MinRestDays is int minR && input.MaxRestDays is int maxR && (minR < 0 || maxR > 365 || minR > maxR))
            errors.Add(UiText.T("فترة راحة البن لازم تكون بين 0 و 365 يوم والأدنى أقل من الأقصى."));

        if (input.DoseToleranceGrams is < 0 or > 10 || input.YieldToleranceGrams is < 0 or > 100 || input.TempToleranceC is < 0 or > 10)
            errors.Add(UiText.T("هوامش السماح خارج المدى المعقول."));

        if (errors.Count == 0)
        {
            var beanId = input.CoffeeBeanId;
            if (beanId != 0 && await _context.CoffeeRecipes.AnyAsync(r =>
                    r.CoffeeBeanId == beanId && r.Method == input.Method && r.IsActive && r.Id != (input.Id ?? 0)) && input.IsActive)
                errors.Add(UiText.T("فيه وصفة نشطة لنفس البن ونفس الطريقة بالفعل."));
        }
        return errors;
    }
}
