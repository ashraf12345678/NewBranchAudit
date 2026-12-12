using System.Globalization;
using System.Security.Claims;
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
/// 2026-10-21: «إعدادات المبيعات» (docs/design/sales/sales-settings.png) — ManageSalesSettings (QM + Ops).
/// Delivery apps: add / edit in a drawer, deactivate / reactivate (never hard-deleted — old entries keep resolving
/// their app). A rate change is a new SalesAppCommissionRate row from its EffectiveFrom (today or later), so saved
/// days keep their snapshot and only days from that date on use the new rate. Channels are read-only; payment
/// methods can be switched on/off (ViaApp is always on — it is the sum of the app lines).
/// </summary>
[Authorize(Policy = Policies.ManageSalesSettings)]
public class SalesSettingsController : Controller
{
    private const decimal MaxRate = 100m;

    private readonly IApplicationDbContext _context;
    private readonly ISalesLookupService _lookup;

    public SalesSettingsController(IApplicationDbContext context, ISalesLookupService lookup)
    {
        _context = context;
        _lookup = lookup;
    }

    private string? UserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await BuildAsync(null, new List<string>(), ct));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveApp(SalesAppForm form, CancellationToken ct)
    {
        var today = AppClock.Today;
        var errors = new List<string>();
        var name = form.NameAr?.Trim();
        var nameEn = string.IsNullOrWhiteSpace(form.NameEn) ? null : form.NameEn.Trim();
        var from = ParseDate(form.EffectiveFrom) ?? today;

        if (string.IsNullOrEmpty(name))
            errors.Add(UiText.T("اكتب اسم التطبيق بالعربي."));
        else if (name.Length > 100 || nameEn?.Length > 100)
            errors.Add(UiText.T("الاسم أطول من 100 حرف."));
        if (form.Rate is not decimal rate || rate < 0 || rate > MaxRate)
            errors.Add(UiText.T("نسبة العمولة لازم تكون بين 0 و 100."));
        else if (decimal.Round(rate, 2) != rate)
            errors.Add(UiText.T("نسبة العمولة بحد أقصى رقمين عشريين."));
        if (!SalesText.AppColors.Contains(form.Color))
            errors.Add(UiText.T("اختار لون من الألوان المتاحة."));
        if (!Enum.IsDefined(form.SettlementCycle))
            errors.Add(UiText.T("اختار دورة التسوية."));
        // النسبة الجديدة بتسري من النهارده لقدّام بس — الأيام اللي فاتت محتفظة بالنسبة اللي اتسجلت بيها.
        if (from < today)
            errors.Add(UiText.T("تاريخ السريان لازم يكون النهارده أو بعده — الأيام اللي فاتت محتفظة بنسبتها."));
        if (name is { Length: > 0 } && await _context.SalesApps.AnyAsync(a => a.NameAr == name && a.Id != (form.Id ?? 0), ct))
            errors.Add(UiText.T("فيه تطبيق بنفس الاسم."));

        SalesApp? app = null;
        if (form.Id is int id)
        {
            app = await _context.SalesApps.Include(a => a.Rates).FirstOrDefaultAsync(a => a.Id == id, ct);
            if (app is null)
                return NotFound();
        }

        if (errors.Count > 0)
            return View(nameof(Index), await BuildAsync(form, errors, ct));

        if (app is null)
        {
            app = new SalesApp
            {
                SortOrder = (await _context.SalesApps.MaxAsync(a => (int?)a.SortOrder, ct) ?? 0) + 1,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = UserId
            };
            _context.SalesApps.Add(app);
        }
        else
        {
            app.UpdatedAt = DateTime.UtcNow;
            app.UpdatedBy = UserId;
        }

        app.NameAr = name!;
        app.NameEn = nameEn;
        app.Color = form.Color!;
        app.SettlementCycle = form.SettlementCycle;

        // نسبة جديدة = سطر جديد في التاريخ (أو تعديل سطر نفس التاريخ لو موجود) — مفيش تعديل لأي يوم اتسجل قبل كده.
        var newRate = form.Rate!.Value;
        if (SalesLookupService.RateOn(app, from) != newRate)
        {
            var sameDay = app.Rates.FirstOrDefault(r => r.EffectiveFrom == from);
            if (sameDay is not null)
            {
                sameDay.Rate = newRate;
                sameDay.UpdatedAt = DateTime.UtcNow;
                sameDay.UpdatedBy = UserId;
            }
            else
                app.Rates.Add(new SalesAppCommissionRate { Rate = newRate, EffectiveFrom = from, CreatedAt = DateTime.UtcNow, CreatedBy = UserId });
        }

        await _context.SaveChangesAsync(CancellationToken.None);
        TempData["ToastSuccess"] = form.Id is null ? UiText.T("تمت إضافة التطبيق.") : UiText.T("تم حفظ التطبيق.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleApp(int id, CancellationToken ct)
    {
        var app = await _context.SalesApps.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (app is null)
            return NotFound();
        app.IsActive = !app.IsActive; // إيقاف بس — التطبيق اللي عليه مبيعات عمره ما بيتمسح
        app.UpdatedAt = DateTime.UtcNow;
        app.UpdatedBy = UserId;
        await _context.SaveChangesAsync(CancellationToken.None);
        TempData["ToastSuccess"] = app.IsActive ? UiText.T("تم تفعيل التطبيق.") : UiText.T("تم إيقاف التطبيق.");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TogglePaymentMethod(SalesPaymentMethod method, CancellationToken ct)
    {
        if (!Enum.IsDefined(method) || method == SalesPaymentMethod.ViaApp)
            return BadRequest();
        var row = await _context.SalesPaymentMethodSettings.FirstOrDefaultAsync(s => s.Method == method, ct);
        if (row is null)
        {
            row = new SalesPaymentMethodSetting { Method = method, IsActive = true };
            _context.SalesPaymentMethodSettings.Add(row);
        }
        row.IsActive = !row.IsActive;
        await _context.SaveChangesAsync(CancellationToken.None);
        TempData["ToastSuccess"] = row.IsActive
            ? UiText.T("تم تفعيل «{0}».", SalesText.Payment(method))
            : UiText.T("تم إيقاف «{0}».", SalesText.Payment(method));
        return RedirectToAction(nameof(Index));
    }

    private async Task<SalesSettingsViewModel> BuildAsync(SalesAppForm? form, List<string> errors, CancellationToken ct)
    {
        var today = AppClock.Today;
        var apps = await _lookup.AppsAsync(includeInactive: true, ct);
        var withSales = (await _context.DailySalesAppLines.Select(l => l.SalesAppId).Distinct().ToListAsync(ct)).ToHashSet();
        var active = await _lookup.ActivePaymentMethodsAsync(ct);

        return new SalesSettingsViewModel
        {
            Today = today,
            Form = form,
            ErrorMessages = errors,
            Apps = apps.Select(a =>
            {
                var next = a.Rates.Where(r => r.EffectiveFrom > today).OrderBy(r => r.EffectiveFrom).FirstOrDefault();
                return new SalesAppRow
                {
                    Id = a.Id,
                    NameAr = a.NameAr,
                    NameEn = a.NameEn,
                    Color = a.Color,
                    SettlementCycle = a.SettlementCycle,
                    IsActive = a.IsActive,
                    CurrentRate = SalesLookupService.RateOn(a, today),
                    NextRate = next?.Rate,
                    NextRateFrom = next?.EffectiveFrom,
                    HasSales = withSales.Contains(a.Id)
                };
            }).ToList(),
            PaymentMethods = SalesText.PaymentMethods.Select(m => (m, active.Contains(m))).ToList()
        };
    }

    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
