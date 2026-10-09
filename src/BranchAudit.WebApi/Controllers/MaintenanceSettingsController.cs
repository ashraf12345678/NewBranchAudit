using System.Globalization;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-06: Maintenance module, phase 4 — «إعدادات الصيانة» + the monthly budget.
/// Index = Policies.ViewMaintenance (MaintenanceManager, QM, CEO see it read-only). Update / SetBudget =
/// Policies.ManageMaintenanceFinance (OperationsManager only; was ApproveMaintenanceSpend until 2026-10-07, when the
/// QualityManager joined that one for approvals only) — enforced here, not only by hiding the forms.
///
/// SLA hours apply to NEW work orders only: a work order copies its hours + due time when it is created
/// (WorkOrderService.AttachIfMaintenanceAsync) and only recomputes on its own priority change — nothing here touches
/// existing WorkOrders rows. Currency is display-only. Every change → MaintenanceSettingsChangeLog (who, when,
/// old → new). Budgets: one company-wide amount per business month; the current and future months are editable,
/// months that are over are read-only.
/// </summary>
[Authorize(Policy = Policies.ViewMaintenance)]
public class MaintenanceSettingsController : Controller
{
    private const int PastMonthsShown = 6;
    private const int FutureMonthsShown = 11;
    private const int MaxHours = 2000;

    private readonly IApplicationDbContext _context;
    private readonly IMaintenanceMetricsService _metrics;
    private readonly IWorkOrderService _workOrders;
    private readonly IAuthorizationService _authorization;
    private readonly UserManager<ApplicationUser> _userManager;

    public MaintenanceSettingsController(IApplicationDbContext context, IMaintenanceMetricsService metrics,
        IWorkOrderService workOrders, IAuthorizationService authorization, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _metrics = metrics;
        _workOrders = workOrders;
        _authorization = authorization;
        _userManager = userManager;
    }

    private string CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<IActionResult> Index() => View(await BuildAsync(new List<string>()));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageMaintenanceFinance)]
    public async Task<IActionResult> Update(int slaHoursUrgent, int slaHoursHigh, int slaHoursNormal, int slaHoursLow,
        decimal vatRatePercent, int? repairTimeTargetHours, int? slaComplianceTargetPercent)
    {
        var errors = new List<string>();
        foreach (var h in new[] { slaHoursUrgent, slaHoursHigh, slaHoursNormal, slaHoursLow })
            if (h < 1 || h > MaxHours)
            {
                errors.Add(UiText.T("ساعات الـSLA لازم تكون بين 1 و {0}.", MaxHours));
                break;
            }
        if (vatRatePercent < 0 || vatRatePercent > 100)
            errors.Add(UiText.T("نسبة الضريبة لازم تكون بين 0 و 100."));
        if (repairTimeTargetHours is < 1 or > MaxHours)
            errors.Add(UiText.T("هدف وقت الإصلاح لازم يكون بين 1 و {0} ساعة، أو فاضي.", MaxHours));
        if (slaComplianceTargetPercent is < 1 or > 100)
            errors.Add(UiText.T("هدف الالتزام بالـSLA لازم يكون بين 1 و 100%، أو فاضي."));
        if (errors.Count > 0)
            return View(nameof(Index), await BuildAsync(errors));

        var settings = await _context.MaintenanceSettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
        if (settings is null)
        {
            settings = new MaintenanceSettings { CreatedAt = DateTime.UtcNow, CreatedBy = CurrentUserId };
            _context.MaintenanceSettings.Add(settings);
        }

        var vat = Math.Round(vatRatePercent, 2, MidpointRounding.AwayFromZero);
        Change(nameof(settings.SlaHoursUrgent), settings.SlaHoursUrgent, slaHoursUrgent, v => settings.SlaHoursUrgent = v);
        Change(nameof(settings.SlaHoursHigh), settings.SlaHoursHigh, slaHoursHigh, v => settings.SlaHoursHigh = v);
        Change(nameof(settings.SlaHoursNormal), settings.SlaHoursNormal, slaHoursNormal, v => settings.SlaHoursNormal = v);
        Change(nameof(settings.SlaHoursLow), settings.SlaHoursLow, slaHoursLow, v => settings.SlaHoursLow = v);
        Change(nameof(settings.VatRatePercent), settings.VatRatePercent, vat, v => settings.VatRatePercent = v);
        Change(nameof(settings.RepairTimeTargetHours), settings.RepairTimeTargetHours, repairTimeTargetHours, v => settings.RepairTimeTargetHours = v);
        Change(nameof(settings.SlaComplianceTargetPercent), settings.SlaComplianceTargetPercent, slaComplianceTargetPercent, v => settings.SlaComplianceTargetPercent = v);

        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = CurrentUserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حفظ إعدادات الصيانة. ساعات الـSLA الجديدة بتتطبق على أوامر العمل الجديدة بس.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Sets (or, with an empty amount, removes) the budget of a month that isn't over yet.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = Policies.ManageMaintenanceFinance)]
    public async Task<IActionResult> SetBudget(int year, int month, decimal? amount)
    {
        var today = AppClock.Today;
        if (month < 1 || month > 12 || year < 2000 || year > today.Year + 5)
            return Back(UiText.T("الشهر غير صحيح."));
        if (year < today.Year || (year == today.Year && month < today.Month))
            return Back(UiText.T("الشهر ده خلص — ميزانيته مقفولة للتعديل."));
        if (amount is <= 0)
            return Back(UiText.T("الميزانية لازم تكون أكبر من صفر (أو سيبها فاضية لإلغائها)."));

        var key = $"Budget {year:0000}-{month:00}";
        var budget = await _context.MaintenanceBudgets.FirstOrDefaultAsync(b => b.Year == year && b.Month == month);
        var oldText = budget is null ? null : Text(budget.Amount);
        var now = DateTime.UtcNow;

        if (amount is null)
        {
            if (budget is null)
                return RedirectToAction(nameof(Index));
            _context.MaintenanceBudgets.Remove(budget);
        }
        else if (budget is null)
        {
            _context.MaintenanceBudgets.Add(new MaintenanceBudget
            {
                Year = year, Month = month, Amount = Math.Round(amount.Value, 2), CreatedAt = now, CreatedBy = CurrentUserId
            });
        }
        else
        {
            if (budget.Amount == Math.Round(amount.Value, 2))
                return RedirectToAction(nameof(Index));
            budget.Amount = Math.Round(amount.Value, 2);
            budget.UpdatedAt = now;
            budget.UpdatedBy = CurrentUserId;
        }

        Log(key, oldText, amount is null ? null : Text(Math.Round(amount.Value, 2)));
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حفظ الميزانية.");
        return RedirectToAction(nameof(Index));
    }

    // ===================== Helpers =====================

    private void Change<T>(string field, T oldValue, T newValue, Action<T> set)
    {
        if (EqualityComparer<T>.Default.Equals(oldValue, newValue))
            return;
        set(newValue);
        Log(field, Text(oldValue), Text(newValue));
    }

    private void Log(string field, string? oldValue, string? newValue) =>
        _context.MaintenanceSettingsChangeLogs.Add(new MaintenanceSettingsChangeLog
        {
            Field = field,
            OldValue = oldValue,
            NewValue = newValue,
            ChangedById = CurrentUserId,
            ChangedAt = DateTime.UtcNow
        });

    private static string? Text(object? value) => value switch
    {
        null => null,
        decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    private IActionResult Back(string error)
    {
        TempData["ToastError"] = error;
        return RedirectToAction(nameof(Index));
    }

    private async Task<MaintenanceSettingsPageViewModel> BuildAsync(List<string> errors)
    {
        var settings = await _context.MaintenanceSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync() ?? new MaintenanceSettings();
        var today = AppClock.Today;
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-PastMonthsShown);
        var last = new DateOnly(today.Year, today.Month, 1).AddMonths(FutureMonthsShown);

        var firstKey = first.Year * 100 + first.Month;
        var lastKey = last.Year * 100 + last.Month;
        var budgets = await _context.MaintenanceBudgets
            .Where(b => b.Year * 100 + b.Month >= firstKey && b.Year * 100 + b.Month <= lastKey)
            .ToDictionaryAsync(b => (b.Year, b.Month), b => b.Amount);

        var scope = await _workOrders.ScopedAsync();
        var rows = new List<MaintenanceBudgetRow>();
        for (var m = first; m <= last; m = m.AddMonths(1))
        {
            var isPast = m.Year < today.Year || (m.Year == today.Year && m.Month < today.Month);
            var isCurrent = m.Year == today.Year && m.Month == today.Month;
            var amount = budgets.TryGetValue((m.Year, m.Month), out var a) ? a : (decimal?)null;
            // Past months: only show the ones that had a budget (no empty history rows).
            if (isPast && amount is null)
                continue;
            rows.Add(new MaintenanceBudgetRow
            {
                Year = m.Year,
                Month = m.Month,
                Amount = amount,
                IsPast = isPast,
                IsCurrent = isCurrent,
                Spend = isPast || isCurrent
                    ? await _metrics.SpendAsync(scope, null, AppClock.StartOfDayUtc(m), AppClock.StartOfDayUtc(m.AddMonths(1)))
                    : null
            });
        }

        var changes = await _context.MaintenanceSettingsChangeLogs.OrderByDescending(l => l.ChangedAt).Take(30).ToListAsync();
        var ids = changes.Select(c => c.ChangedById).Distinct().ToList();
        var names = await _userManager.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);

        return new MaintenanceSettingsPageViewModel
        {
            Settings = settings,
            CanEdit = (await _authorization.AuthorizeAsync(User, Policies.ManageMaintenanceFinance)).Succeeded,
            Budgets = rows,
            Changes = changes.Select(c => new SettingsChangeRow
            {
                ChangedAt = c.ChangedAt,
                Field = c.Field,
                OldValue = c.OldValue,
                NewValue = c.NewValue,
                ChangedByName = names.GetValueOrDefault(c.ChangedById) ?? UiText.T("غير معروف")
            }).ToList(),
            ErrorMessages = errors
        };
    }
}
