using System.Data;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Menu;
using BranchAudit.Application.Pos;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services.Pos;

// ------------------------------------------------------------------ inputs / results (JSON)

public sealed class PosLineInput
{
    public int SizeId { get; set; }
    public int Quantity { get; set; }
    public string? Note { get; set; }
}

public sealed class PosPaymentInput
{
    public string? Method { get; set; }
    public decimal Amount { get; set; }
    public decimal? Tendered { get; set; }
}

public sealed class PosSubmitInput
{
    public int BranchId { get; set; }
    /// <summary>A held order being resumed (null = a new order).</summary>
    public int? OrderId { get; set; }
    public string? Channel { get; set; }
    public int? AppId { get; set; }
    public string? Note { get; set; }
    public List<PosLineInput> Lines { get; set; } = new();
    /// <summary>"hold" or "pay".</summary>
    public string? Intent { get; set; }
    public List<PosPaymentInput> Payments { get; set; } = new();
    /// <summary>The total the cart showed — a different server total (a price changed meanwhile) → 409 «prices_changed».</summary>
    public decimal? ExpectedTotal { get; set; }
}

public sealed class PosRefundLineInput
{
    public int LineId { get; set; }
    public int Quantity { get; set; }
}

public sealed class PosRefundInput
{
    public int OrderId { get; set; }
    public string? Reason { get; set; }
    public string? Method { get; set; }
    public List<PosRefundLineInput> Lines { get; set; } = new();
}

/// <summary>What a POS action answers (the JS shows Error, keeps the cart, and acts on Code).</summary>
public sealed class PosResult
{
    public int Status { get; init; } = 200;
    public bool Ok => Status == 200;
    public string? Error { get; init; }
    /// <summary>"no_shift", "returned", "prices_changed", "conflict", "unavailable" … (null = generic).</summary>
    public string? Code { get; init; }
    public int? OrderId { get; init; }
    public int? Number { get; init; }
    public decimal Subtotal { get; init; }
    public decimal Vat { get; init; }
    public decimal Total { get; init; }
    public decimal Change { get; init; }
    public object? Data { get; init; }

    public static PosResult Fail(int status, string error, string? code = null, object? data = null) =>
        new() { Status = status, Error = error, Code = code, Data = data };
}

/// <summary>Live numbers of the cashier's own shift (top bar «مبيعات شيفتك» / «طلباتك», bottom «المعلّقة»).</summary>
public sealed record PosShiftStats(decimal Sales, int Orders, int Held);

public interface IPosOrderService
{
    Task<PosResult> SubmitAsync(ClaimsPrincipal user, PosSubmitInput input, CancellationToken ct);
    Task<PosResult> ResumeAsync(ClaimsPrincipal user, int orderId, CancellationToken ct);
    Task<PosResult> CancelHeldAsync(ClaimsPrincipal user, int orderId, CancellationToken ct);
    Task<PosResult> VoidAsync(ClaimsPrincipal user, int orderId, string? reason, CancellationToken ct);
    Task<PosResult> RefundAsync(ClaimsPrincipal user, PosRefundInput input, CancellationToken ct);
    Task<PosShiftStats> StatsAsync(int salesShiftEntryId, CancellationToken ct);

    /// <summary>The cashier's usable open POS shift on the branch (status 200), or why not (no_shift / returned / 403).</summary>
    Task<(PosShiftInfo? Shift, PosResult? Problem)> CashierShiftAsync(ClaimsPrincipal user, int branchId, CancellationToken ct);
}

/// <summary>
/// 2026-12-01: POS — THE only place an order changes (create / hold / pay / resume / cancel / void / refund). Rules =
/// Application/Pos/PosOrderRules; price / availability = IPosCatalog (MenuQueries); shift = IPosShiftGateway.
///   • A sale needs UsePos on the branch, the branch switch ON and the cashier's OWN open POS shift (a shift returned by
///     the branch manager sells nothing new — only void / refund and close again).
///   • Prices are always resolved on the server at that moment (a held order is re-priced when it is paid); an unavailable
///     size is refused; a total that differs from what the cart showed → 409 «prices_changed» with the fresh prices.
///   • A sale is NEVER blocked by stock (ingredients are consumed at the inventory day close, phase 4).
///   • Number: allocated from PosSequences (MERGE … WITH (HOLDLOCK)) in the SAME Serializable transaction that first saves
///     the order — a failure rolls the increment back (gap-free); a deadlock / unique clash is retried in a fresh scope.
///   • Void (VoidPosOrders + reason): a paid sale order whose shift is still open and whose ingredients were not consumed by
///     a closed inventory day. Refund (RefundPosOrders + reason): a NEW paid order with negative lines (same snapshot prices
///     and VAT), on an open POS shift of the branch (the refunder's own, else the first open one), quantities ≤ what is
///     left to refund; refunded food is NOT restocked separately — the negative lines simply reduce the day's recipe
///     consumption (documented in pos.md).
/// </summary>
public class PosOrderService : IPosOrderService
{
    private const int MaxAttempts = 3;

    private readonly IApplicationDbContext _context;
    private readonly IPosAccess _access;
    private readonly IPosCatalog _catalog;
    private readonly IPosShiftGateway _shifts;
    private readonly IPosBranchSwitch _switch;
    private readonly IMoneySettingsService _money;
    private readonly MenuOptions _menu;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PosOrderService> _logger;

    public PosOrderService(IApplicationDbContext context, IPosAccess access, IPosCatalog catalog, IPosShiftGateway shifts, IPosBranchSwitch @switch,
        IMoneySettingsService money, IOptions<MenuOptions> menu, IServiceScopeFactory scopes, ILogger<PosOrderService> logger)
    {
        _context = context;
        _access = access;
        _catalog = catalog;
        _shifts = shifts;
        _switch = @switch;
        _money = money;
        _menu = menu.Value;
        _scopes = scopes;
        _logger = logger;
    }

    private static string UserIdOf(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // ===================================================================== cashier shift

    public async Task<(PosShiftInfo? Shift, PosResult? Problem)> CashierShiftAsync(ClaimsPrincipal user, int branchId, CancellationToken ct)
    {
        if (!await _access.CoversAsync(user, Policies.UsePos, branchId))
            return (null, PosResult.Fail(403, UiText.T("الفرع ده مش في نطاقك.")));
        if (!await _switch.UsesPosAsync(branchId, ct))
            return (null, PosResult.Fail(400, UiText.T("الفرع ده مش مفعّل عليه نقطة البيع."), "not_pos"));
        var shift = await _shifts.OpenShiftOfAsync(UserIdOf(user), branchId, ct);
        if (shift is null || !shift.IsPos)
            return (null, PosResult.Fail(400, UiText.T("افتح الشيفت أولًا."), "no_shift"));
        if (shift.DayApproved)
            return (null, PosResult.Fail(400, UiText.T("يوم المبيعات ده اتعتمد."), "no_shift"));
        if (shift.IsReturned)
            return (shift, PosResult.Fail(400, UiText.T("الشيفت راجع من مدير الفرع — مفيش بيع جديد عليه، راجعه وقفّله تاني."), "returned"));
        return (shift, null);
    }

    // ===================================================================== submit (hold / pay)

    private sealed record PlannedLine(PosSellableSize Size, int Quantity, string? Note, int? RecipeVersionId, PosLineAmounts Amounts);

    public async Task<PosResult> SubmitAsync(ClaimsPrincipal user, PosSubmitInput input, CancellationToken ct)
    {
        var pay = input.Intent == "pay";
        if (!pay && input.Intent != "hold")
            return PosResult.Fail(400, UiText.T("طلب غير معروف."));
        var (shift, problem) = await CashierShiftAsync(user, input.BranchId, ct);
        if (problem is not null)
            return problem;
        var userId = UserIdOf(user);

        // channel (+ app) — the Sales module's own definitions
        if (!Enum.TryParse<SalesChannel>(input.Channel, out var channel) || !Enum.IsDefined(channel))
            return PosResult.Fail(400, UiText.T("اختار نوع الطلب."));
        PosSalesApp? app = null;
        if (channel == SalesChannel.DeliveryApps)
        {
            app = (await _shifts.AppsAsync(ct)).FirstOrDefault(a => a.Id == input.AppId);
            if (app is null)
                return PosResult.Fail(400, UiText.T("اختار تطبيق التوصيل."));
            if (!app.HasRate)
                return PosResult.Fail(400, UiText.T("«{0}» مالوش نسبة عمولة سارية النهارده — راجع «إعدادات المبيعات».", UiLanguage.Pick(app.Name, app.NameEn)));
        }
        var note = Clean(input.Note);
        if (note?.Length > PosOrderRules.MaxNoteLength)
            return PosResult.Fail(400, UiText.T("الملاحظة أطول من {0} حرف.", PosOrderRules.MaxNoteLength));

        // lines — priced NOW on the server
        if (input.Lines.Count == 0)
            return PosResult.Fail(400, UiText.T("الطلب فاضي."));
        if (input.Lines.Count > PosOrderRules.MaxLines)
            return PosResult.Fail(400, UiText.T("الطلب أكبر من {0} سطر.", PosOrderRules.MaxLines));
        var sizes = await _catalog.SizesAsync(input.BranchId, input.Lines.Select(l => l.SizeId).Distinct().ToList(), ct);
        var now = DateTime.UtcNow;
        var versions = await _catalog.RecipeVersionsAsync(sizes.Values.Select(s => s.ProductId).Distinct().ToList(), now, ct);
        var money = await _money.GetAsync(ct);
        var vatRate = money.VatRatePercent;
        var inclVat = _menu.PricesIncludeVat;
        var planned = new List<PlannedLine>();
        foreach (var l in input.Lines)
        {
            if (!sizes.TryGetValue(l.SizeId, out var size))
                return PosResult.Fail(400, UiText.T("صنف مش موجود في المنيو — حدّث الصفحة."), "unavailable");
            if (!size.IsAvailable)
                return PosResult.Fail(400, UiText.T("«{0}» مش متاح دلوقتي — شيله من الطلب.", PosText.ProductName(size.ProductName, size.ProductNameEn)), "unavailable",
                    new { sizeId = size.SizeId });
            if (!PosOrderRules.IsValidQuantity(l.Quantity))
                return PosResult.Fail(400, UiText.T("الكمية لازم تكون من 1 لـ {0}.", PosOrderRules.MaxQuantity));
            var lineNote = Clean(l.Note);
            if (lineNote?.Length > PosOrderRules.MaxNoteLength)
                return PosResult.Fail(400, UiText.T("ملاحظة التحضير أطول من {0} حرف.", PosOrderRules.MaxNoteLength));
            planned.Add(new PlannedLine(size, l.Quantity, lineNote, versions.TryGetValue(size.ProductId, out var v) ? v : null,
                PosOrderRules.Line(size.Price, l.Quantity, vatRate, inclVat)));
        }
        var totals = PosOrderRules.Totals(planned.Select(p => p.Amounts));
        if (input.ExpectedTotal is decimal expected && expected != totals.Total)
            return PosResult.Fail(409, UiText.T("الأسعار اتغيّرت من شوية — راجع الإجمالي الجديد وادفع تاني."), "prices_changed",
                new { prices = planned.Select(p => new { sizeId = p.Size.SizeId, price = p.Size.Price }).Distinct().ToList(), total = totals.Total });

        // payments
        var payments = new List<PosPayment>();
        decimal change = 0m;
        if (pay)
        {
            if (channel == SalesChannel.DeliveryApps)
                payments.Add(new PosPayment { Method = SalesPaymentMethod.ViaApp, Amount = totals.Total }); // paid through the app
            else
            {
                var methods = await _shifts.PaymentMethodsAsync(ct);
                if (input.Payments.Count == 0 || input.Payments.Count > PosOrderRules.MaxPayments)
                    return PosResult.Fail(400, UiText.T("اختار طريقة الدفع."));
                foreach (var p in input.Payments)
                {
                    if (!Enum.TryParse<SalesPaymentMethod>(p.Method, out var method) || !methods.Contains(method)
                        || !PosOrderRules.IsAllowedMethod(channel, method))
                        return PosResult.Fail(400, UiText.T("طريقة الدفع مش متاحة."));
                    if (!PosOrderRules.IsValidAmount(p.Amount) || p.Amount == 0)
                        return PosResult.Fail(400, UiText.T("مبلغ الدفع مش صحيح."));
                    var tendered = method == SalesPaymentMethod.Cash ? p.Tendered : null;
                    if (!PosOrderRules.IsValidTendered(p.Amount, tendered))
                        return PosResult.Fail(400, UiText.T("المبلغ المستلم أقل من المطلوب."));
                    var ch = PosOrderRules.Change(p.Amount, tendered);
                    change += ch ?? 0m;
                    payments.Add(new PosPayment { Method = method, Amount = p.Amount, Tendered = tendered, Change = ch });
                }
                if (!PosOrderRules.PaymentsCover(totals.Total, payments.Select(p => p.Amount)))
                    return PosResult.Fail(400, UiText.T("المدفوع ({0}) مش مساوي للإجمالي ({1}).",
                        PosText.Amount(payments.Sum(p => p.Amount)), PosText.Amount(totals.Total)), "payments");
            }
        }

        // persist (Serializable; number from PosSequences; retried in a fresh scope on a deadlock / unique clash)
        for (var attempt = 1; ; attempt++)
        {
            using var scope = _scopes.CreateScope();
            var ctx = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            try
            {
                await using var tx = await ctx.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                // the shift is re-read inside the transaction: a close at the same moment either waits or wins (never misses a payment)
                var live = await scope.ServiceProvider.GetRequiredService<IPosShiftGateway>().GetAsync(shift!.ShiftEntryId, ct);
                if (live is null || !live.IsOpen || live.IsReturned)
                    return PosResult.Fail(400, UiText.T("الشيفت اتقفل — افتح شيفت جديد."), "no_shift");
                PosOrder order;
                if (input.OrderId is int existingId)
                {
                    var found = await ctx.PosOrders.Include(o => o.Lines).Include(o => o.Payments).FirstOrDefaultAsync(o => o.Id == existingId, ct);
                    if (found is null || found.BranchId != input.BranchId)
                        return PosResult.Fail(404, UiText.T("الطلب مش موجود."));
                    if (found.SalesShiftEntryId != shift!.ShiftEntryId || found.CashierUserId != userId)
                        return PosResult.Fail(403, UiText.T("الطلب ده مش على شيفتك."));
                    if (!PosOrderRules.CanApply(found.Status, pay ? PosOrderAction.Pay : PosOrderAction.Hold))
                        return PosResult.Fail(400, UiText.T("الطلب ده اتقفل خلاص."), "conflict");
                    ctx.PosOrderLines.RemoveRange(found.Lines);
                    ctx.PosPayments.RemoveRange(found.Payments);
                    found.Lines.Clear();
                    found.Payments.Clear();
                    found.UpdatedAt = now;
                    order = found;
                }
                else
                {
                    order = new PosOrder
                    {
                        BranchId = input.BranchId, BusinessDate = shift!.BusinessDate, SalesShiftEntryId = shift.ShiftEntryId,
                        CashierUserId = userId, CreatedAt = now, CreatedBy = userId,
                        Number = await NextNumberAsync(ctx, input.BranchId, ct)
                    };
                    ctx.PosOrders.Add(order);
                }
                Fill(order, channel, app, note, planned, totals, vatRate, inclVat);
                foreach (var p in payments)
                    order.Payments.Add(new PosPayment { Method = p.Method, Amount = p.Amount, Tendered = p.Tendered, Change = p.Change });
                order.Status = PosOrderRules.Next(order.Status, pay ? PosOrderAction.Pay : PosOrderAction.Hold);
                if (pay)
                    order.PaidAt = now;
                await ctx.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new PosResult
                {
                    OrderId = order.Id, Number = order.Number, Subtotal = order.Subtotal, Vat = order.Vat, Total = order.Total, Change = change
                };
            }
            catch (Exception ex) when (IsRetryable(ex) && attempt < MaxAttempts)
            {
                _logger.LogInformation(ex, "POS order save retry {Attempt} (branch {BranchId})", attempt, input.BranchId);
            }
            catch (Exception ex) when (IsRetryable(ex) || ex is DbUpdateConcurrencyException)
            {
                _logger.LogWarning(ex, "POS order save conflict (branch {BranchId})", input.BranchId);
                return PosResult.Fail(409, UiText.T("حصل تعارض في الحفظ — الطلب لسه في الشاشة، جرّب تاني."), "conflict");
            }
        }
    }

    private static void Fill(PosOrder order, SalesChannel channel, PosSalesApp? app, string? note, List<PlannedLine> planned, PosOrderTotals totals,
        decimal vatRate, bool inclVat)
    {
        order.Channel = channel;
        order.SalesAppId = app?.Id;
        order.SalesAppName = app is null ? null : app.Name;
        order.Note = note;
        order.VatRatePercent = vatRate;
        order.PricesIncludeVat = inclVat;
        order.Subtotal = totals.Subtotal;
        order.Vat = totals.Vat;
        order.Total = totals.Total;
        var sort = 0;
        foreach (var p in planned)
            order.Lines.Add(new PosOrderLine
            {
                ProductId = p.Size.ProductId, ProductSizeId = p.Size.SizeId, ProductName = p.Size.ProductName, ProductNameEn = p.Size.ProductNameEn,
                SizeName = p.Size.SizeName, SizeNameEn = p.Size.SizeNameEn, SizeFactor = p.Size.SizeFactor, Quantity = p.Quantity,
                UnitPrice = p.Size.Price, LineNet = p.Amounts.Net, LineVat = p.Amounts.Vat, LineTotal = p.Amounts.Total, Note = p.Note,
                RecipeVersionId = p.RecipeVersionId, SortOrder = sort++
            });
    }

    /// <summary>The branch's next order number — inside the caller's Serializable transaction (rolled back with it).</summary>
    private static async Task<int> NextNumberAsync(IApplicationDbContext ctx, int branchId, CancellationToken ct)
    {
        var rows = await ctx.PosSequences.FromSqlInterpolated($@"MERGE [PosSequences] WITH (HOLDLOCK) AS t
USING (SELECT {branchId} AS [BranchId]) AS s ON t.[BranchId] = s.[BranchId]
WHEN MATCHED THEN UPDATE SET t.[LastNumber] = t.[LastNumber] + 1
WHEN NOT MATCHED THEN INSERT ([BranchId], [LastNumber]) VALUES (s.[BranchId], 1)
OUTPUT inserted.[BranchId], inserted.[LastNumber];").AsNoTracking().ToListAsync(ct);
        return rows.Single().LastNumber;
    }

    private static bool IsRetryable(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
            if (e is Microsoft.Data.SqlClient.SqlException { Number: 1205 or 2601 or 2627 })
                return true;
        return false;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ===================================================================== held orders

    public async Task<PosResult> ResumeAsync(ClaimsPrincipal user, int orderId, CancellationToken ct)
    {
        var order = await _context.PosOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
            return PosResult.Fail(404, UiText.T("الطلب مش موجود."));
        var (shift, problem) = await CashierShiftAsync(user, order.BranchId, ct);
        if (problem is not null)
            return problem;
        if (order.SalesShiftEntryId != shift!.ShiftEntryId || order.CashierUserId != UserIdOf(user))
            return PosResult.Fail(403, UiText.T("الطلب ده مش على شيفتك."));
        if (order.Status != PosOrderStatus.Open)
            return PosResult.Fail(400, UiText.T("الطلب ده مش معلّق."));
        return new PosResult
        {
            OrderId = order.Id, Number = order.Number, Total = order.Total,
            Data = new
            {
                channel = order.Channel.ToString(), appId = order.SalesAppId, note = order.Note,
                lines = order.Lines.OrderBy(l => l.SortOrder).Select(l => new { sizeId = l.ProductSizeId, productId = l.ProductId, quantity = l.Quantity, note = l.Note })
            }
        };
    }

    public async Task<PosResult> CancelHeldAsync(ClaimsPrincipal user, int orderId, CancellationToken ct)
    {
        var order = await _context.PosOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
            return PosResult.Fail(404, UiText.T("الطلب مش موجود."));
        if (!await _access.CoversAsync(user, Policies.UsePos, order.BranchId) || order.CashierUserId != UserIdOf(user))
            return PosResult.Fail(403, UiText.T("الطلب ده مش على شيفتك."));
        var shift = await _shifts.GetAsync(order.SalesShiftEntryId, ct);
        if (shift is null || !shift.IsOpen)
            return PosResult.Fail(400, UiText.T("الشيفت اتقفل."));
        if (!PosOrderRules.CanApply(order.Status, PosOrderAction.Cancel))
            return PosResult.Fail(400, UiText.T("الطلب ده مش معلّق."));
        order.Status = PosOrderRules.Next(order.Status, PosOrderAction.Cancel);
        order.CancelledAt = DateTime.UtcNow;
        order.CancelledBy = UserIdOf(user);
        order.UpdatedAt = order.CancelledAt;
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return PosResult.Fail(409, UiText.T("الطلب اتغيّر من شوية — حدّث الصفحة."), "conflict");
        }
        return new PosResult { OrderId = order.Id, Number = order.Number };
    }

    // ===================================================================== void / refund

    public async Task<PosResult> VoidAsync(ClaimsPrincipal user, int orderId, string? reason, CancellationToken ct)
    {
        var order = await _context.PosOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null)
            return PosResult.Fail(404, UiText.T("الطلب مش موجود."));
        if (!await _access.CoversAsync(user, Policies.VoidPosOrders, order.BranchId))
            return PosResult.Fail(403, UiText.T("مش مسموح لك تلغي طلبات الفرع ده."));
        reason = Clean(reason);
        if (reason is null)
            return PosResult.Fail(400, UiText.T("سبب الإلغاء مطلوب."));
        if (reason.Length > PosOrderRules.MaxReasonLength)
            return PosResult.Fail(400, UiText.T("السبب أطول من {0} حرف.", PosOrderRules.MaxReasonLength));
        var shift = await _shifts.GetAsync(order.SalesShiftEntryId, ct);
        var shiftOpen = shift is not null && shift.IsOpen && shift.BusinessDate == _shifts.BusinessDay();
        if (!PosOrderRules.CanVoid(order.Status, order.RefundOfOrderId is not null, shiftOpen, order.ConsumedInDayId is not null))
            return PosResult.Fail(400, order.ConsumedInDayId is not null
                ? UiText.T("مكوّنات الطلب ده اتخصمت في جرد يوم متقفل — اعمل مرتجع بدل الإلغاء.")
                : !shiftOpen
                    ? UiText.T("الإلغاء بيكون في نفس الشيفت قبل ما يتقفل بس — بعد كده اعمل مرتجع.")
                    : UiText.T("الطلب ده مش مدفوع (أو هو نفسه مرتجع)."));
        var userId = UserIdOf(user);
        order.Status = PosOrderRules.Next(order.Status, PosOrderAction.Void);
        order.VoidedAt = DateTime.UtcNow;
        order.VoidedBy = userId;
        order.VoidReason = reason;
        order.UpdatedAt = order.VoidedAt;
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return PosResult.Fail(409, UiText.T("الطلب اتغيّر من شوية — حدّث الصفحة."), "conflict");
        }
        return new PosResult { OrderId = order.Id, Number = order.Number, Total = order.Total };
    }

    public async Task<PosResult> RefundAsync(ClaimsPrincipal user, PosRefundInput input, CancellationToken ct)
    {
        var original = await _context.PosOrders.AsNoTracking().Include(o => o.Lines).Include(o => o.Payments)
            .FirstOrDefaultAsync(o => o.Id == input.OrderId, ct);
        if (original is null)
            return PosResult.Fail(404, UiText.T("الطلب مش موجود."));
        if (!await _access.CoversAsync(user, Policies.RefundPosOrders, original.BranchId))
            return PosResult.Fail(403, UiText.T("مش مسموح لك تعمل مرتجع لطلبات الفرع ده."));
        var reason = Clean(input.Reason);
        if (reason is null)
            return PosResult.Fail(400, UiText.T("سبب المرتجع مطلوب."));
        if (reason.Length > PosOrderRules.MaxReasonLength)
            return PosResult.Fail(400, UiText.T("السبب أطول من {0} حرف.", PosOrderRules.MaxReasonLength));
        if (original.Status != PosOrderStatus.Paid || original.RefundOfOrderId is not null)
            return PosResult.Fail(400, UiText.T("المرتجع بيكون لطلب مدفوع بس."));

        // what is left to refund per line
        var refunded = await _context.PosOrderLines.AsNoTracking()
            .Where(l => l.Order.RefundOfOrderId == original.Id && l.Order.Status == PosOrderStatus.Paid && l.RefundOfLineId != null)
            .GroupBy(l => l.RefundOfLineId!.Value).Select(g => new { LineId = g.Key, Qty = -g.Sum(l => l.Quantity) }).ToDictionaryAsync(g => g.LineId, g => g.Qty, ct);
        var picks = input.Lines.Where(l => l.Quantity > 0).ToList();
        if (picks.Count == 0)
            return PosResult.Fail(400, UiText.T("اختار الأصناف والكميات اللي هترجع."));
        var lines = new List<(Domain.Pos.PosOrderLine Line, int Qty)>();
        foreach (var p in picks)
        {
            var line = original.Lines.FirstOrDefault(l => l.Id == p.LineId);
            if (line is null)
                return PosResult.Fail(400, UiText.T("سطر مش في الطلب ده."));
            var left = line.Quantity - refunded.GetValueOrDefault(line.Id);
            if (p.Quantity > left)
                return PosResult.Fail(400, UiText.T("«{0}»: الباقي للمرتجع {1} بس.", PosText.ProductName(line.ProductName, line.ProductNameEn), left));
            lines.Add((line, p.Quantity));
        }

        // the method the money goes back with (an app order goes back through the app)
        SalesPaymentMethod method;
        if (original.Channel == SalesChannel.DeliveryApps)
            method = SalesPaymentMethod.ViaApp;
        else if (!Enum.TryParse(input.Method, out method) || !(await _shifts.PaymentMethodsAsync(ct)).Contains(method))
            return PosResult.Fail(400, UiText.T("اختار طريقة رد المبلغ."));

        // the open POS shift it lands on: the refunder's own, else the branch's first open one
        var userId = UserIdOf(user);
        var open = await _shifts.OpenPosShiftsAsync(original.BranchId, ct);
        var target = open.FirstOrDefault(s => s.CashierUserId == userId && !s.IsReturned) ?? open.FirstOrDefault(s => !s.IsReturned)
            ?? open.FirstOrDefault();
        if (target is null)
            return PosResult.Fail(400, UiText.T("مفيش شيفت نقطة بيع مفتوح في الفرع النهارده — المرتجع بيتسجل على شيفت مفتوح."));

        var amounts = lines.Select(x => PosOrderRules.Line(x.Line.UnitPrice, -x.Qty, original.VatRatePercent, original.PricesIncludeVat)).ToList();
        var totals = PosOrderRules.Totals(amounts);
        var now = DateTime.UtcNow;
        for (var attempt = 1; ; attempt++)
        {
            using var scope = _scopes.CreateScope();
            var ctx = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            try
            {
                await using var tx = await ctx.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var live = await scope.ServiceProvider.GetRequiredService<IPosShiftGateway>().GetAsync(target.ShiftEntryId, ct);
                if (live is null || !live.IsOpen)
                    return PosResult.Fail(409, UiText.T("الشيفت اتقفل من شوية — جرّب تاني."), "conflict");
                // re-check inside the transaction: nothing refunded meanwhile beyond what is left
                var again = await ctx.PosOrderLines.AsNoTracking()
                    .Where(l => l.Order.RefundOfOrderId == original.Id && l.Order.Status == PosOrderStatus.Paid && l.RefundOfLineId != null)
                    .GroupBy(l => l.RefundOfLineId!.Value).Select(g => new { LineId = g.Key, Qty = -g.Sum(l => l.Quantity) }).ToDictionaryAsync(g => g.LineId, g => g.Qty, ct);
                if (lines.Any(x => x.Qty > x.Line.Quantity - again.GetValueOrDefault(x.Line.Id)))
                    return PosResult.Fail(409, UiText.T("فيه مرتجع اتسجل على الطلب ده من شوية — حدّث الصفحة."), "conflict");
                var order = new PosOrder
                {
                    BranchId = original.BranchId, BusinessDate = target.BusinessDate, SalesShiftEntryId = target.ShiftEntryId,
                    CashierUserId = target.CashierUserId, CreatedAt = now, CreatedBy = userId, PaidAt = now,
                    Channel = original.Channel, SalesAppId = original.SalesAppId, SalesAppName = original.SalesAppName,
                    VatRatePercent = original.VatRatePercent, PricesIncludeVat = original.PricesIncludeVat,
                    Subtotal = totals.Subtotal, Vat = totals.Vat, Total = totals.Total,
                    RefundOfOrderId = original.Id, Reason = reason, Status = PosOrderStatus.Paid,
                    Number = await NextNumberAsync(ctx, original.BranchId, ct)
                };
                var sort = 0;
                foreach (var ((line, qty), a) in lines.Zip(amounts))
                    order.Lines.Add(new Domain.Pos.PosOrderLine
                    {
                        ProductId = line.ProductId, ProductSizeId = line.ProductSizeId, ProductName = line.ProductName, ProductNameEn = line.ProductNameEn,
                        SizeName = line.SizeName, SizeNameEn = line.SizeNameEn, SizeFactor = line.SizeFactor, Quantity = -qty, UnitPrice = line.UnitPrice,
                        LineNet = a.Net, LineVat = a.Vat, LineTotal = a.Total, RecipeVersionId = line.RecipeVersionId, RefundOfLineId = line.Id, SortOrder = sort++
                    });
                order.Payments.Add(new PosPayment { Method = method, Amount = totals.Total });
                ctx.PosOrders.Add(order);
                await ctx.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new PosResult { OrderId = order.Id, Number = order.Number, Subtotal = order.Subtotal, Vat = order.Vat, Total = order.Total };
            }
            catch (Exception ex) when (IsRetryable(ex) && attempt < MaxAttempts)
            {
                _logger.LogInformation(ex, "POS refund retry {Attempt}", attempt);
            }
            catch (Exception ex) when (IsRetryable(ex))
            {
                _logger.LogWarning(ex, "POS refund conflict (order {OrderId})", original.Id);
                return PosResult.Fail(409, UiText.T("حصل تعارض في الحفظ — جرّب تاني."), "conflict");
            }
        }
    }

    // ===================================================================== live numbers

    public async Task<PosShiftStats> StatsAsync(int salesShiftEntryId, CancellationToken ct)
    {
        var rows = await _context.PosOrders.AsNoTracking().Where(o => o.SalesShiftEntryId == salesShiftEntryId)
            .Select(o => new { o.Status, o.Total, IsRefund = o.RefundOfOrderId != null }).ToListAsync(ct);
        return new PosShiftStats(rows.Where(r => r.Status == PosOrderStatus.Paid).Sum(r => r.Total),
            rows.Count(r => r.Status == PosOrderStatus.Paid && !r.IsRefund), rows.Count(r => r.Status == PosOrderStatus.Open));
    }
}
