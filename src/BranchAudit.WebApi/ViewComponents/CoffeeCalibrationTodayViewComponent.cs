using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.ViewComponents;

public sealed class CoffeeCalibrationTodayModel
{
    public HashSet<CalibrationShift> TodayShifts { get; init; } = new();
    public CalibrationMonthStats Month { get; init; } = new();
}

/// <summary>
/// 2026-10-13: «معايرة القهوة اليوم» card on the Branch Manager home (Dashboard/BranchHome) — today's 3 shift badges +
/// this month's pass rate, linking to Calibrations/Index. Self-contained so BranchHomeService/its view model stay
/// unchanged; renders nothing without ViewCalibrations or when the branch is outside the caller's scope.
/// </summary>
public class CoffeeCalibrationTodayViewComponent : ViewComponent
{
    private readonly ICalibrationStatsService _stats;
    private readonly IAuthorizationService _authorization;

    public CoffeeCalibrationTodayViewComponent(ICalibrationStatsService stats, IAuthorizationService authorization)
    {
        _stats = stats;
        _authorization = authorization;
    }

    public async Task<IViewComponentResult> InvokeAsync(int branchId)
    {
        if (!(await _authorization.AuthorizeAsync(UserClaimsPrincipal, Policies.ViewCalibrations)).Succeeded)
            return Content(string.Empty);
        var month = await _stats.BranchMonthAsync(branchId, CalibrationStatsService.MonthStart(AppClock.Today));
        if (month is null)
            return Content(string.Empty);

        return View(new CoffeeCalibrationTodayModel
        {
            TodayShifts = await _stats.TodayShiftsAsync(branchId),
            Month = month
        });
    }
}
