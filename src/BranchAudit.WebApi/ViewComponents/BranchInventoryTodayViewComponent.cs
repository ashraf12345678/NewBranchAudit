using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.ViewComponents;

public sealed class BranchInventoryTodayModel
{
    public int BranchId { get; init; }
    public DateOnly Today { get; init; }
    /// <summary>null = nobody opened today's sheet yet.</summary>
    public BranchInventoryDayStatus? Status { get; init; }
    public int OpenPastDays { get; init; }
    public int BelowMin { get; init; }
}

/// <summary>
/// 2026-11-28: «جرد اليوم» card on the Branch Manager home (Dashboard/BranchHome) — today's sheet status, past days still
/// open, items below the branch minimum; links to BranchInventory/Index. Self-contained like CoffeeCalibrationToday;
/// renders nothing without ViewBranchInventory / EnterBranchInventory on that branch.
/// </summary>
public class BranchInventoryTodayViewComponent : ViewComponent
{
    private readonly IApplicationDbContext _context;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IBranchInventoryService _days;

    public BranchInventoryTodayViewComponent(IApplicationDbContext context, IAuthorizationService authorization, IOrgScopeService scope,
        IBranchInventoryService days)
    {
        _context = context;
        _authorization = authorization;
        _scope = scope;
        _days = days;
    }

    public async Task<IViewComponentResult> InvokeAsync(int branchId)
    {
        var allowed = false;
        foreach (var key in new[] { Policies.EnterBranchInventory, Policies.ViewBranchInventory })
            if ((await _authorization.AuthorizeAsync(UserClaimsPrincipal, key)).Succeeded && (await _scope.ScopeAsync(UserClaimsPrincipal, key)).AllowsBranch(branchId))
                allowed = true;
        if (!allowed)
            return Content(string.Empty);

        var today = _days.BusinessToday();
        var status = await _context.BranchInventoryDays.AsNoTracking().Where(d => d.BranchId == branchId && d.BusinessDate == today)
            .Select(d => (BranchInventoryDayStatus?)d.Status).FirstOrDefaultAsync();
        return View(new BranchInventoryTodayModel
        {
            BranchId = branchId,
            Today = today,
            Status = status,
            OpenPastDays = (await BranchInventoryQueries.OpenDaysBeforeAsync(_context, branchId, today, default)).Count,
            BelowMin = await BranchInventoryQueries.BelowMinCountAsync(_context, branchId, default)
        });
    }
}
