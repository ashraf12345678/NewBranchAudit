using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;

namespace BranchAudit.Application.Pos;

/// <summary>The money of one line.</summary>
public sealed record PosLineAmounts(decimal Net, decimal Vat, decimal Total);

/// <summary>The money of an order.</summary>
public sealed record PosOrderTotals(decimal Subtotal, decimal Vat, decimal Total);

/// <summary>Something done to an order.</summary>
public enum PosOrderAction
{
    /// <summary>Save an open order to resume later («تعليق»), or update a held one.</summary>
    Hold,
    Pay,
    Void,
    Cancel
}

/// <summary>
/// 2026-12-01: POS («نقطة البيع») — THE rules of an order (one place). wwwroot/js/pos.js MIRRORS <see cref="Line"/> /
/// <see cref="Totals"/> / <see cref="Change"/> for the live cart only (in integer cents — keep in sync); the server
/// always recomputes from the effective branch price and its answer wins.
///
/// VAT (rate = MoneySettings.VatRatePercent, «prices include VAT» = Menu:PricesIncludeVat — never hard-coded), per LINE,
/// rounded to 2 decimals half away from zero:
///   • prices include VAT: LineTotal = UnitPrice × Qty; LineNet = round(LineTotal ÷ (1 + rate)); LineVat = LineTotal − LineNet;
///   • prices are net:     LineNet = UnitPrice × Qty;   LineVat = round(LineNet × rate);       LineTotal = LineNet + LineVat.
/// Order: Subtotal = Σ LineNet, Vat = Σ LineVat, Total = Σ LineTotal (so the receipt's lines always add up).
///
/// State machine: Open —Hold→ Open · Open —Pay→ Paid · Open —Cancel→ Cancelled · Paid —Void→ Voided. Paid / Voided /
/// Cancelled are final (a paid mistake after the shift = a refund ORDER, never an edit).
/// Payment: Σ payments = Total exactly (split allowed); a cash payment may hand over more (Tendered) → Change.
/// </summary>
public static class PosOrderRules
{
    public const int MaxLines = 60;
    public const int MaxQuantity = 999;
    public const int MaxNoteLength = 200;
    public const int MaxReasonLength = 300;
    public const int MaxPayments = 6;
    public const decimal MaxTendered = 1_000_000m;

    private static readonly Dictionary<(PosOrderStatus From, PosOrderAction Action), PosOrderStatus> Transitions = new()
    {
        [(PosOrderStatus.Open, PosOrderAction.Hold)] = PosOrderStatus.Open,
        [(PosOrderStatus.Open, PosOrderAction.Pay)] = PosOrderStatus.Paid,
        [(PosOrderStatus.Open, PosOrderAction.Cancel)] = PosOrderStatus.Cancelled,
        [(PosOrderStatus.Paid, PosOrderAction.Void)] = PosOrderStatus.Voided,
    };

    public static bool CanApply(PosOrderStatus from, PosOrderAction action) => Transitions.ContainsKey((from, action));

    public static PosOrderStatus Next(PosOrderStatus from, PosOrderAction action) =>
        Transitions.TryGetValue((from, action), out var next)
            ? next
            : throw new InvalidOperationException($"POS order: {action} is not allowed from {from}.");

    public static decimal Round2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>The money of one line (quantity may be negative on a refund order — the signs follow).</summary>
    public static PosLineAmounts Line(decimal unitPrice, int quantity, decimal vatPercent, bool pricesIncludeVat)
    {
        var rate = vatPercent > 0m ? vatPercent / 100m : 0m;
        var amount = Round2(unitPrice * quantity);
        if (pricesIncludeVat)
        {
            var net = Round2(amount / (1m + rate));
            return new PosLineAmounts(net, amount - net, amount);
        }
        var vat = Round2(amount * rate);
        return new PosLineAmounts(amount, vat, amount + vat);
    }

    public static PosOrderTotals Totals(IEnumerable<PosLineAmounts> lines)
    {
        decimal net = 0, vat = 0, total = 0;
        foreach (var l in lines)
        {
            net += l.Net;
            vat += l.Vat;
            total += l.Total;
        }
        return new PosOrderTotals(net, vat, total);
    }

    public static bool IsValidQuantity(int q) => q >= 1 && q <= MaxQuantity;

    public static bool IsValidAmount(decimal a) => a >= 0m && a <= MaxTendered && Round2(a) == a;

    /// <summary>Σ payments must equal the total exactly (2 decimals).</summary>
    public static bool PaymentsCover(decimal total, IEnumerable<decimal> amounts) => amounts.Sum() == total;

    /// <summary>Change of a cash payment: what was handed over − what it pays (null when nothing extra was handed over).
    /// Tendered below the amount is invalid (null result + the caller refuses).</summary>
    public static decimal? Change(decimal amount, decimal? tendered) =>
        tendered is decimal t && t > amount ? t - amount : null;

    public static bool IsValidTendered(decimal amount, decimal? tendered) => tendered is null || (tendered >= amount && IsValidAmount(tendered.Value));

    /// <summary>
    /// Void: only a Paid sale order (not a refund order), on a shift that is still open, and not yet consumed by a closed
    /// inventory day (after that = a refund order). The permission (VoidPosOrders) and the reason are checked by the caller.
    /// </summary>
    public static bool CanVoid(PosOrderStatus status, bool isRefundOrder, bool shiftOpen, bool consumed) =>
        CanApply(status, PosOrderAction.Void) && !isRefundOrder && shiftOpen && !consumed;

    /// <summary>The payment methods the cashier may pick for a channel: an app order is paid «عبر التطبيق» only.</summary>
    public static bool IsAllowedMethod(SalesChannel channel, SalesPaymentMethod method) =>
        channel == SalesChannel.DeliveryApps ? method == SalesPaymentMethod.ViaApp : method != SalesPaymentMethod.ViaApp;
}
