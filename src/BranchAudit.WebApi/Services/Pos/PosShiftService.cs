using System.Data;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Pos;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services.Pos;

public interface IPosShiftService
{
    Task<PosResult> OpenAsync(ClaimsPrincipal user, int branchId, SalesShift shift, CancellationToken ct);
    Task<PosCloseViewModel?> BuildCloseAsync(ClaimsPrincipal user, int branchId, CancellationToken ct);
    Task<PosResult> CloseAsync(ClaimsPrincipal user, int branchId, decimal? countedCash, string? note, CancellationToken ct);
}

/// <summary>
/// 2026-12-01: POS — the cashier opens his OWN shift (a free one of the business day, IPosShiftGateway = the «تسجيل الشيفت»
/// rules) and closes it on the POS (pos-5-shift-close.png): the Sales lines are DERIVED by IPosShiftTotals and locked
/// («من نقطة البيع»); the cashier types only the counted cash (+ an optional note). Close is refused while a held / open
/// order exists. Close runs in ONE Serializable transaction (the totals are read inside it, so a payment at the same moment
/// either lands before the totals or is refused because the shift is closed) and writes the Sales shift + a PosShiftClose
/// row in one SaveChanges. The branch manager then approves the day on «المبيعات اليومية» (unchanged).
/// </summary>
public class PosShiftService : IPosShiftService
{
    public const decimal MaxCash = 100_000_000m;
    public const int MaxNoteLength = 500;

    private readonly IApplicationDbContext _context;
    private readonly IPosAccess _access;
    private readonly IPosShiftGateway _shifts;
    private readonly IPosShiftTotals _totals;
    private readonly IPosOrderService _orders;
    private readonly IPosBranchSwitch _switch;
    private readonly ISalesMetricsService _names;
    private readonly IMoneySettingsService _money;
    private readonly ILogger<PosShiftService> _logger;

    public PosShiftService(IApplicationDbContext context, IPosAccess access, IPosShiftGateway shifts, IPosShiftTotals totals, IPosOrderService orders,
        IPosBranchSwitch @switch, ISalesMetricsService names, IMoneySettingsService money, ILogger<PosShiftService> logger)
    {
        _context = context;
        _access = access;
        _shifts = shifts;
        _totals = totals;
        _orders = orders;
        _switch = @switch;
        _names = names;
        _money = money;
        _logger = logger;
    }

    private static string UserIdOf(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    public async Task<PosResult> OpenAsync(ClaimsPrincipal user, int branchId, SalesShift shift, CancellationToken ct)
    {
        if (!await _access.CoversAsync(user, Policies.UsePos, branchId))
            return PosResult.Fail(403, UiText.T("الفرع ده مش في نطاقك."));
        if (!await _switch.UsesPosAsync(branchId, ct))
            return PosResult.Fail(400, UiText.T("الفرع ده مش مفعّل عليه نقطة البيع."), "not_pos");
        var (opened, error) = await _shifts.OpenAsync(branchId, shift, UserIdOf(user), ct);
        return opened is null ? PosResult.Fail(400, error ?? UiText.T("تعذّر فتح الشيفت.")) : new PosResult { Data = new { shiftId = opened.ShiftEntryId } };
    }

    public async Task<PosCloseViewModel?> BuildCloseAsync(ClaimsPrincipal user, int branchId, CancellationToken ct)
    {
        var (shift, problem) = await _orders.CashierShiftAsync(user, branchId, ct);
        if (shift is null)
            return problem?.Status == 403 ? null : new PosCloseViewModel { BranchId = branchId, NoShift = true };
        var s = await _totals.ForShiftAsync(shift.ShiftEntryId, ct);
        var names = await _names.UserNamesAsync(new[] { shift.CashierUserId, shift.ReturnedBy ?? string.Empty }, ct);
        var appNames = s.AppNames.ToDictionary(a => a.SalesAppId, a => a.Name);
        var apps = (await _shifts.AppsAsync(ct)).ToDictionary(a => a.Id, a => UiLanguage.Pick(a.Name, a.NameEn));
        var vm = new PosCloseViewModel
        {
            BranchId = branchId,
            ShiftId = shift.ShiftEntryId,
            ShiftName = SalesText.Shift(shift.Shift),
            BusinessDate = shift.BusinessDate,
            CashierName = names.GetValueOrDefault(shift.CashierUserId, string.Empty),
            Gross = s.Lines.Gross,
            Tax = s.Lines.Tax,
            Orders = s.Lines.Orders,
            AverageOrder = s.AverageOrder,
            ExpectedCash = s.ExpectedCash,
            OpenOrders = s.OpenOrders,
            VoidedOrders = s.VoidedOrders,
            RefundOrders = s.RefundOrders,
            IsReturned = shift.IsReturned,
            ReturnNote = shift.IsReturned ? shift.ReturnNote : null,
            ReturnedByName = shift.ReturnedBy is string rb ? names.GetValueOrDefault(rb) : null,
            Money = await _money.GetAsync(ct)
        };
        foreach (var (channel, amount, orders) in s.Lines.Channels.Where(c => c.Channel != SalesChannel.DeliveryApps))
            vm.Channels.Add(new PosCloseRow(PosText.Channel(channel), amount, orders));
        foreach (var (appId, amount, orders) in s.Lines.Apps)
            vm.Channels.Add(new PosCloseRow(apps.GetValueOrDefault(appId) ?? appNames.GetValueOrDefault(appId) ?? "#" + appId, amount, orders));
        foreach (var (method, amount, orders) in s.Lines.Payments)
            vm.Payments.Add(new PosCloseRow(PosText.Payment(method), amount, orders));
        return vm;
    }

    public async Task<PosResult> CloseAsync(ClaimsPrincipal user, int branchId, decimal? countedCash, string? note, CancellationToken ct)
    {
        var (shift, problem) = await _orders.CashierShiftAsync(user, branchId, ct);
        if (shift is null)
            return problem ?? PosResult.Fail(400, UiText.T("افتح الشيفت أولًا."), "no_shift");
        if (countedCash is not decimal counted || counted < 0 || counted > MaxCash || PosOrderRules.Round2(counted) != counted)
            return PosResult.Fail(400, UiText.T("اكتب النقد الفعلي اللي في الدرج (رقم موجب، لحد رقمين عشريين)."));
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > MaxNoteLength)
            return PosResult.Fail(400, UiText.T("الملاحظة أطول من {0} حرف.", MaxNoteLength));
        var userId = UserIdOf(user);

        try
        {
            await using var tx = await _context.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var s = await _totals.ForShiftAsync(shift.ShiftEntryId, ct);
            if (s.OpenOrders > 0)
                return PosResult.Fail(400, UiText.T("فيه {0} طلب معلّق — ادفعه أو شيله قبل إقفال الشيفت.", s.OpenOrders), "held");
            var error = await _shifts.CloseAsync(shift.ShiftEntryId, userId, s.Lines, note, ct);
            if (error is not null)
                return PosResult.Fail(400, error);
            _context.PosShiftCloses.Add(new PosShiftClose
            {
                SalesShiftEntryId = shift.ShiftEntryId, BranchId = branchId, BusinessDate = shift.BusinessDate, CashierUserId = shift.CashierUserId,
                Gross = s.Lines.Gross, Orders = s.Lines.Orders, ExpectedCash = s.ExpectedCash, CountedCash = counted,
                Difference = counted - s.ExpectedCash, Note = note, ClosedAt = DateTime.UtcNow, ClosedBy = userId
            });
            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new PosResult { Total = s.Lines.Gross, Data = new { difference = counted - s.ExpectedCash } };
        }
        catch (Exception ex) when (ex is DbUpdateException || ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 1205 }
                                   || ex is Microsoft.Data.SqlClient.SqlException { Number: 1205 })
        {
            _logger.LogWarning(ex, "POS shift close conflict (shift {ShiftId})", shift.ShiftEntryId);
            return PosResult.Fail(409, UiText.T("حصل تعارض — جرّب تقفل تاني."), "conflict");
        }
    }
}
