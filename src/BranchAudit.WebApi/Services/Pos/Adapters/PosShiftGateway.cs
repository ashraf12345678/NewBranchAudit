using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Application.Sales;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services.Pos.Adapters;

/// <summary>
/// 2026-12-01: POS → Sales adapter (IPosShiftGateway) — the ONLY place the POS reads or writes the Sales module, and it
/// does so with the Sales module's own rules (nothing bent):
///   • business day = ISalesLookupService.BusinessDay (SalesBusinessDay + Sales:NightShiftCutoffHour);
///   • open = pick a FREE shift of the business day — one cashier per shift (unique day + shift), an approved day is
///     locked — exactly the «تسجيل الشيفت» rules; the shift is marked Source = Pos (its lines are POS-derived);
///   • close = the shift's channel / app / payment lines are REPLACED by the derived ones in one SaveChanges, the app
///     lines carry the commission snapshot of SalesCommission with the rate of the business day (SalesLookupService.RateOn),
///     and SalesEntryChecks must pass (they do by construction); then Status = Closed, ClosedAt — the branch manager approves
///     the day or returns the shift on «المبيعات اليومية», unchanged. Writes only on the business day (as the Sales module).
/// On extraction this becomes an API client of the Sales module.
/// </summary>
public class PosShiftGateway : IPosShiftGateway
{
    private readonly IApplicationDbContext _context;
    private readonly ISalesLookupService _lookup;

    public PosShiftGateway(IApplicationDbContext context, ISalesLookupService lookup)
    {
        _context = context;
        _lookup = lookup;
    }

    public DateOnly BusinessDay() => _lookup.BusinessDay();

    private static PosShiftInfo Info(SalesShiftEntry s, DailySalesEntry d) =>
        new(s.Id, d.BranchId, d.BusinessDate, s.Shift, s.CashierUserId, s.Status, s.Source, s.CreatedAt,
            d.Status == SalesEntryStatus.Approved, s.ReturnedAt, s.ReturnNote, s.ReturnedBy);

    public async Task<PosShiftInfo?> GetAsync(int shiftEntryId, CancellationToken ct)
    {
        var s = await _context.SalesShiftEntries.AsNoTracking().Include(x => x.Day).FirstOrDefaultAsync(x => x.Id == shiftEntryId, ct);
        return s is null ? null : Info(s, s.Day);
    }


    public async Task<Dictionary<int, PosShiftInfo>> ShiftsAsync(IReadOnlyCollection<int> shiftEntryIds, CancellationToken ct)
    {
        if (shiftEntryIds.Count == 0)
            return new();
        var rows = await _context.SalesShiftEntries.AsNoTracking().Include(x => x.Day).Where(x => shiftEntryIds.Contains(x.Id)).ToListAsync(ct);
        return rows.ToDictionary(s => s.Id, s => Info(s, s.Day));
    }

    public async Task<List<PosShiftInfo>> PosShiftsOfDayAsync(int branchId, DateOnly businessDate, CancellationToken ct)
    {
        var rows = await _context.SalesShiftEntries.AsNoTracking().Include(x => x.Day)
            .Where(x => x.Source == SalesEntrySource.Pos && x.Day.BranchId == branchId && x.Day.BusinessDate == businessDate)
            .OrderBy(x => x.Shift).ToListAsync(ct);
        return rows.Select(s => Info(s, s.Day)).ToList();
    }
    public async Task<PosShiftInfo?> OpenShiftOfAsync(string userId, int branchId, CancellationToken ct)
    {
        var day = BusinessDay();
        var s = await _context.SalesShiftEntries.AsNoTracking().Include(x => x.Day)
            .Where(x => x.CashierUserId == userId && x.Status == SalesShiftStatus.Open && x.Day.BranchId == branchId && x.Day.BusinessDate == day)
            .OrderBy(x => x.Shift).FirstOrDefaultAsync(ct);
        return s is null ? null : Info(s, s.Day);
    }

    public async Task<List<PosShiftInfo>> OpenPosShiftsAsync(int branchId, CancellationToken ct)
    {
        var day = BusinessDay();
        var rows = await _context.SalesShiftEntries.AsNoTracking().Include(x => x.Day)
            .Where(x => x.Status == SalesShiftStatus.Open && x.Source == SalesEntrySource.Pos && x.Day.BranchId == branchId && x.Day.BusinessDate == day)
            .OrderBy(x => x.Shift).ToListAsync(ct);
        return rows.Select(s => Info(s, s.Day)).ToList();
    }

    public async Task<IReadOnlyList<PosShiftChip>> ChipsAsync(int branchId, string userId, CancellationToken ct)
    {
        var day = BusinessDay();
        var shifts = await _context.SalesShiftEntries.AsNoTracking()
            .Where(x => x.Day.BranchId == branchId && x.Day.BusinessDate == day)
            .Select(x => new { x.Shift, x.Status, x.CashierUserId }).ToListAsync(ct);
        return SalesText.Shifts.Select(s =>
        {
            var x = shifts.FirstOrDefault(e => e.Shift == s);
            return new PosShiftChip(s, x is null, x?.CashierUserId == userId, x?.Status, x?.CashierUserId);
        }).ToList();
    }

    public async Task<(PosShiftInfo? Shift, string? Error)> OpenAsync(int branchId, SalesShift shift, string userId, CancellationToken ct)
    {
        if (!Enum.IsDefined(shift))
            return (null, UiText.T("الشيفت مش موجود."));
        var businessDay = BusinessDay();
        var day = await _context.DailySalesEntries.Include(d => d.Shifts)
            .FirstOrDefaultAsync(d => d.BranchId == branchId && d.BusinessDate == businessDay, ct);
        if (day?.Status == SalesEntryStatus.Approved)
            return (null, UiText.T("يوم المبيعات ده اتعتمد — مينفعش تفتح شيفت عليه."));
        if (day?.Shifts.Any(s => s.CashierUserId == userId && s.Status == SalesShiftStatus.Open) == true)
            return (null, UiText.T("عندك شيفت مفتوح النهارده — قفّله الأول."));
        var existing = day?.Shifts.FirstOrDefault(s => s.Shift == shift);
        if (existing is not null)
            return (null, UiText.T("الشيفت ده متسجّل باسم حد تاني أو اتقفل — اختار شيفت فاضي."));

        var now = DateTime.UtcNow;
        if (day is null)
        {
            day = new DailySalesEntry { BranchId = branchId, BusinessDate = businessDay, CreatedAt = now, CreatedBy = userId };
            _context.DailySalesEntries.Add(day);
        }
        var entry = new SalesShiftEntry
        {
            Shift = shift, CashierUserId = userId, Source = SalesEntrySource.Pos, Status = SalesShiftStatus.Open, CreatedAt = now, CreatedBy = userId
        };
        day.Shifts.Add(entry);
        try
        {
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            // the unique (branch, day) / (day, shift) indexes — another cashier took this shift a moment ago
            return (null, UiText.T("الشيفت ده اتسجل من شوية من حساب تاني — حدّث الصفحة."));
        }
        return (Info(entry, day), null);
    }

    public async Task<string?> CloseAsync(int shiftEntryId, string userId, PosShiftLines lines, string? notes, CancellationToken ct)
    {
        var entry = await _context.SalesShiftEntries.Include(s => s.Day)
            .Include(s => s.ChannelLines).Include(s => s.AppLines).Include(s => s.PaymentLines)
            .AsSplitQuery().FirstOrDefaultAsync(s => s.Id == shiftEntryId, ct);
        if (entry is null)
            return UiText.T("الشيفت مش موجود.");
        if (entry.Day.BusinessDate != BusinessDay())
            return UiText.T("ده شيفت يوم فات — المبيعات بتتسجل على اليوم التجاري الحالي بس.");
        if (entry.Day.Status == SalesEntryStatus.Approved || entry.Status != SalesShiftStatus.Open || entry.CashierUserId != userId
            || entry.Source != SalesEntrySource.Pos)
            return UiText.T("الشيفت ده مش مفتوح باسمك.");

        // commission snapshot = the Sales rule, with the rate of the business day
        var apps = await _lookup.AppsAsync(includeInactive: true, ct);
        var appLines = new List<DailySalesAppLine>();
        foreach (var (appId, amount, orders) in lines.Apps)
        {
            var app = apps.FirstOrDefault(a => a.Id == appId);
            if (app is null)
                return UiText.T("تطبيق توصيل مش متاح.");
            var rate = SalesLookupService.RateOn(app, entry.Day.BusinessDate);
            if (rate is null)
                return UiText.T("«{0}» مالوش نسبة عمولة سارية النهارده — راجع «إعدادات المبيعات».", SalesText.AppName(app));
            appLines.Add(new DailySalesAppLine
            {
                SalesAppId = appId, Amount = amount, Orders = orders, CommissionRate = rate.Value,
                CommissionAmount = SalesCommission.Commission(amount, rate.Value)
            });
        }
        var channelLines = lines.Channels.Select(c => new DailySalesChannelLine { Channel = c.Channel, Amount = c.Amount, Orders = c.Orders }).ToList();
        var paymentLines = lines.Payments.Select(p => new DailySalesPaymentLine { Method = p.Method, Amount = p.Amount, Orders = p.Orders }).ToList();

        var checks = SalesEntryChecks.Run(lines.Gross, channelLines.Sum(l => l.Amount), paymentLines.Sum(l => l.Amount), appLines.Sum(l => l.Amount),
            channelLines.Where(l => l.Channel == SalesChannel.DeliveryApps).Sum(l => l.Amount));
        if (!SalesEntryChecks.AllPass(checks))
            return UiText.T("أرقام الشيفت مش متطابقة (القنوات / طرق الدفع / التطبيقات) — بلّغ مدير الفرع.");

        var now = DateTime.UtcNow;
        _context.DailySalesChannelLines.RemoveRange(entry.ChannelLines);
        _context.DailySalesAppLines.RemoveRange(entry.AppLines);
        _context.DailySalesPaymentLines.RemoveRange(entry.PaymentLines);
        entry.ChannelLines.Clear();
        entry.AppLines.Clear();
        entry.PaymentLines.Clear();
        foreach (var l in channelLines) entry.ChannelLines.Add(l);
        foreach (var l in appLines) entry.AppLines.Add(l);
        foreach (var l in paymentLines) entry.PaymentLines.Add(l);
        entry.Gross = lines.Gross;
        entry.Tax = lines.Tax;
        entry.Orders = lines.Orders;
        entry.Discounts = 0m; // discounts are not in this phase (extension point)
        entry.VoidCount = lines.VoidCount;
        entry.VoidAmount = lines.VoidAmount;
        entry.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        entry.Status = SalesShiftStatus.Closed;
        entry.ClosedAt = now;
        entry.UpdatedAt = now;
        entry.UpdatedBy = userId;
        // the caller saves (together with its own PosShiftClose row) — one SaveChanges
        return null;
    }

    public async Task<IReadOnlyList<PosSalesApp>> AppsAsync(CancellationToken ct)
    {
        var day = BusinessDay();
        return (await _lookup.AppsAsync(includeInactive: false, ct))
            .Select(a => new PosSalesApp(a.Id, a.NameAr, a.NameEn, a.Color, SalesLookupService.RateOn(a, day) is not null)).ToList();
    }

    public async Task<IReadOnlyList<SalesPaymentMethod>> PaymentMethodsAsync(CancellationToken ct)
    {
        var active = await _lookup.ActivePaymentMethodsAsync(ct);
        return SalesText.PaymentMethods.Where(m => m != SalesPaymentMethod.ViaApp && active.Contains(m)).ToList();
    }
}
