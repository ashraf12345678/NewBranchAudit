using BranchAudit.Application.Calibrations;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services;

/// <summary>One branch's numbers for one month. Each entry (bean) = one calibration.</summary>
public sealed class CalibrationMonthStats
{
    public int Pass { get; init; }
    public int Fail { get; init; }
    public decimal TotalWasteGrams { get; init; }
    public decimal PassRate => CalibrationRating.PassRate(Pass, Fail);
    public int Total => Pass + Fail;
    public CalibrationRatingLevel Rating { get; init; }
}

public sealed class CalibrationBranchRow
{
    public int BranchId { get; init; }
    public string BranchName { get; init; } = string.Empty;
    public CalibrationMonthStats Month { get; init; } = new();
    public HashSet<CalibrationShift> TodayShifts { get; init; } = new();
}

public sealed class CalibrationBeanWaste
{
    public int BeanId { get; init; }
    public string BeanName { get; init; } = string.Empty;
    public decimal WasteGrams { get; init; }
    /// <summary>0–1 share of the network's waste this month.</summary>
    public decimal Share { get; init; }
    public WasteShareLevel Level { get; init; }
}

/// <summary>
/// 2026-10-13: Coffee Calibration — every calibration number (KPI cards, ranking, today's shifts, waste by bean, the
/// BranchHome card). ALWAYS scoped through IBranchAccessService: a branch outside the caller's scope returns nothing.
/// The rating rule itself lives only in Application/Calibrations/CalibrationRating.
/// </summary>
public interface ICalibrationStatsService
{
    /// <summary>One branch, one month (null when the branch is outside the caller's scope).</summary>
    Task<CalibrationMonthStats?> BranchMonthAsync(int branchId, DateOnly monthStart, CancellationToken ct = default);

    /// <summary>The shifts of today (AppClock.Today) that already have a session at this branch (empty when out of scope).</summary>
    Task<HashSet<CalibrationShift>> TodayShiftsAsync(int branchId, CancellationToken ct = default);

    /// <summary>Every active branch in scope: month stats + today's shifts, sorted by pass rate desc, then lower waste.</summary>
    Task<List<CalibrationBranchRow>> NetworkAsync(DateOnly monthStart, CancellationToken ct = default);

    /// <summary>Waste by bean for the month, over the branches in scope, highest first.</summary>
    Task<List<CalibrationBeanWaste>> WasteByBeanAsync(DateOnly monthStart, CancellationToken ct = default);

    CoffeeCalibrationOptions Options { get; }
}

public class CalibrationStatsService : ICalibrationStatsService
{
    private readonly IApplicationDbContext _context;
    private readonly IBranchAccessService _branchAccess;

    public CalibrationStatsService(IApplicationDbContext context, IBranchAccessService branchAccess, IOptions<CoffeeCalibrationOptions> options)
    {
        _context = context;
        _branchAccess = branchAccess;
        Options = options.Value;
    }

    public CoffeeCalibrationOptions Options { get; }

    public static DateOnly MonthStart(DateOnly date) => new(date.Year, date.Month, 1);

    public async Task<CalibrationMonthStats?> BranchMonthAsync(int branchId, DateOnly monthStart, CancellationToken ct = default)
    {
        if (!await _branchAccess.CanAccessBranchAsync(branchId))
            return null;
        var rows = await MonthTotalsAsync(new HashSet<int> { branchId }, monthStart, ct);
        return rows.TryGetValue(branchId, out var s) ? s : Build(0, 0, 0);
    }

    public async Task<HashSet<CalibrationShift>> TodayShiftsAsync(int branchId, CancellationToken ct = default)
    {
        if (!await _branchAccess.CanAccessBranchAsync(branchId))
            return new HashSet<CalibrationShift>();
        var today = AppClock.Today;
        return (await _context.CalibrationSessions
            .Where(s => s.BranchId == branchId && s.BusinessDate == today)
            .Select(s => s.Shift)
            .ToListAsync(ct)).ToHashSet();
    }

    public async Task<List<CalibrationBranchRow>> NetworkAsync(DateOnly monthStart, CancellationToken ct = default)
    {
        var scope = await _branchAccess.GetAccessibleBranchIdsAsync();
        var branches = await _context.Branches
            .Where(b => b.IsActive && (scope == null || scope.Contains(b.Id)))
            .Select(b => new { b.Id, b.Name, b.NameEn })
            .ToListAsync(ct);
        var ids = branches.Select(b => b.Id).ToHashSet();

        var totals = await MonthTotalsAsync(ids, monthStart, ct);
        var today = AppClock.Today;
        var todaySessions = await _context.CalibrationSessions
            .Where(s => s.BusinessDate == today && ids.Contains(s.BranchId))
            .Select(s => new { s.BranchId, s.Shift })
            .ToListAsync(ct);

        return branches
            .Select(b => new CalibrationBranchRow
            {
                BranchId = b.Id,
                BranchName = UiLanguage.Pick(b.Name, b.NameEn),
                Month = totals.TryGetValue(b.Id, out var s) ? s : Build(0, 0, 0),
                TodayShifts = todaySessions.Where(x => x.BranchId == b.Id).Select(x => x.Shift).ToHashSet()
            })
            .OrderByDescending(r => r.Month.PassRate)
            .ThenBy(r => r.Month.TotalWasteGrams)
            .ThenBy(r => r.BranchName)
            .ToList();
    }

    public async Task<List<CalibrationBeanWaste>> WasteByBeanAsync(DateOnly monthStart, CancellationToken ct = default)
    {
        var scope = await _branchAccess.GetAccessibleBranchIdsAsync();
        var monthEnd = monthStart.AddMonths(1);
        var rows = await _context.CalibrationEntries
            .Where(e => e.Session.BusinessDate >= monthStart && e.Session.BusinessDate < monthEnd
                        && (scope == null || scope.Contains(e.Session.BranchId)))
            .GroupBy(e => new { e.Recipe.CoffeeBeanId, e.Recipe.Bean.NameAr, e.Recipe.Bean.NameEn })
            .Select(g => new { g.Key.CoffeeBeanId, g.Key.NameAr, g.Key.NameEn, Waste = g.Sum(e => e.WasteGrams) })
            .ToListAsync(ct);

        var total = rows.Sum(r => r.Waste);
        return rows
            .Select(r =>
            {
                var share = total > 0 ? r.Waste / total : 0m;
                return new CalibrationBeanWaste
                {
                    BeanId = r.CoffeeBeanId,
                    BeanName = UiLanguage.Pick(r.NameAr, r.NameEn),
                    WasteGrams = r.Waste,
                    Share = share,
                    Level = CalibrationRating.ShareLevel(share)
                };
            })
            .OrderByDescending(r => r.WasteGrams)
            .ToList();
    }

    private async Task<Dictionary<int, CalibrationMonthStats>> MonthTotalsAsync(HashSet<int> branchIds, DateOnly monthStart, CancellationToken ct)
    {
        var monthEnd = monthStart.AddMonths(1);
        var rows = await _context.CalibrationEntries
            .Where(e => e.Session.BusinessDate >= monthStart && e.Session.BusinessDate < monthEnd && branchIds.Contains(e.Session.BranchId))
            .GroupBy(e => e.Session.BranchId)
            .Select(g => new
            {
                BranchId = g.Key,
                Pass = g.Count(e => e.Result == CalibrationResult.Pass),
                Fail = g.Count(e => e.Result == CalibrationResult.Fail),
                Waste = g.Sum(e => e.WasteGrams)
            })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.BranchId, r => Build(r.Pass, r.Fail, r.Waste));
    }

    private CalibrationMonthStats Build(int pass, int fail, decimal waste) => new()
    {
        Pass = pass,
        Fail = fail,
        TotalWasteGrams = waste,
        Rating = CalibrationRating.Of(CalibrationRating.PassRate(pass, fail), waste, Options)
    };
}
