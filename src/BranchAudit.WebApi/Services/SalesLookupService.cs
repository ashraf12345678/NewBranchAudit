using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-21: Sales — the lookups every sales page shares: delivery apps with their rate history and the payment-method
/// switches. (2026-10-24: the separate cashier list is gone — a cashier is a system user, see SalesShiftEntry.CashierUserId.) Rates are resolved only through Application/Sales/SalesCommission.RateOn.
/// </summary>
public interface ISalesLookupService
{
    /// <summary>Apps (with Rates loaded), ordered for display. includeInactive = settings / reports.</summary>
    Task<List<SalesApp>> AppsAsync(bool includeInactive, CancellationToken ct = default);

    /// <summary>The methods switched on (ViaApp always included).</summary>
    Task<HashSet<SalesPaymentMethod>> ActivePaymentMethodsAsync(CancellationToken ct = default);

    /// <summary>2026-10-24: the sales business day now (SalesBusinessDay: before the night cutoff = yesterday).</summary>
    DateOnly BusinessDay();
}

public class SalesLookupService : ISalesLookupService
{
    private readonly IApplicationDbContext _context;
    private readonly SalesOptions _options;

    public SalesLookupService(IApplicationDbContext context, Microsoft.Extensions.Options.IOptions<SalesOptions> options)
    {
        _context = context;
        _options = options.Value;
    }

    public DateOnly BusinessDay() => SalesBusinessDay.For(BranchAudit.Domain.Common.AppClock.Now, _options.NightShiftCutoffHour);

    public Task<List<SalesApp>> AppsAsync(bool includeInactive, CancellationToken ct = default) =>
        _context.SalesApps.AsNoTracking().Include(a => a.Rates)
            .Where(a => includeInactive || a.IsActive)
            .OrderByDescending(a => a.IsActive).ThenBy(a => a.SortOrder).ThenBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<HashSet<SalesPaymentMethod>> ActivePaymentMethodsAsync(CancellationToken ct = default)
    {
        var rows = await _context.SalesPaymentMethodSettings.AsNoTracking().ToListAsync(ct);
        // a method without a row (seed not applied) counts as on
        var set = SalesText.PaymentMethods.Where(m => rows.FirstOrDefault(r => r.Method == m)?.IsActive ?? true).ToHashSet();
        set.Add(SalesPaymentMethod.ViaApp);
        return set;
    }

    /// <summary>The rate of an app on a day (Rates must be loaded).</summary>
    public static decimal? RateOn(SalesApp app, DateOnly day) =>
        SalesCommission.RateOn(app.Rates.Select(r => (r.EffectiveFrom, r.Rate)), day);
}
