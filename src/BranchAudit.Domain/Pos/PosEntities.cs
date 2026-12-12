using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Pos;

// 2026-12-01: Built-in POS («نقطة البيع»), inventory phase 4. A SELF-CONTAINED module so it can later be extracted into its
// own application (MemoryClaude/pos.md → «Extraction»). Rules:
//   • every table is prefixed «Pos»; NO foreign key from a Pos table into the rest of the system — BranchId,
//     ProductId / ProductSizeId, SalesShiftEntryId, SalesAppId, CashierUserId, RecipeVersionId and ConsumedInDayId are
//     plain columns + indexes (soft references). The only FKs are between Pos tables (lines / payments → order);
//   • the POS talks to the rest only through Application/Pos/Contracts (IPosCatalog, IPosShiftGateway, IPosBranchSwitch)
//     and the rest reads it only through IPosConsumptionSource / IPosShiftTotals — nothing else queries Pos tables;
//   • orders keep SNAPSHOTS (names, unit price, VAT rate, line totals, size factor, recipe version) so history never
//     changes when the menu changes. A Paid order is never edited: a mistake = a void (same open shift) or a refund order.
// Rules of an order (state machine, totals, VAT, split payment) = Application/Pos/PosOrderRules only.
// EXTENSION POINTS (not built): discounts / promotions / coupons (a PosOrderAdjustment table + a rule in PosOrderRules),
// offline mode, card terminals, kitchen display, modifiers, customers, ZATCA e-invoicing (Number is per-branch gap-free,
// VAT is snapshotted per line and paid orders are immutable so a hash chain / QR can be added later).

/// <summary>
/// One POS order of a branch. <see cref="Number"/> = the branch's running number (gap-free, unique per branch; allocated
/// from <see cref="PosSequence"/> in the same Serializable transaction that first saves the order — a failed payment of a
/// new order rolls back and uses no number). Status: Open (= held «معلّق», resumed by the same cashier on the same shift)
/// → Paid → Voided; Open → Cancelled. A refund = a NEW Paid order with negative lines and <see cref="RefundOfOrderId"/>.
/// </summary>
public class PosOrder
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public int Number { get; set; }
    /// <summary>The Sales business day of the shift (Application/Sales/SalesBusinessDay).</summary>
    public DateOnly BusinessDate { get; set; }
    /// <summary>Soft reference to the Sales module's SalesShiftEntry (the cashier's open POS shift).</summary>
    public int SalesShiftEntryId { get; set; }
    public string CashierUserId { get; set; } = string.Empty;

    /// <summary>The Sales module's channel (DineIn = داخل الفرع, Takeaway = سفري, DirectDelivery = توصيل مباشر,
    /// DeliveryApps = توصيل عبر تطبيق + <see cref="SalesAppId"/>).</summary>
    public SalesChannel Channel { get; set; } = SalesChannel.DineIn;
    /// <summary>Soft reference to SalesApp when <see cref="Channel"/> = DeliveryApps.</summary>
    public int? SalesAppId { get; set; }
    public string? SalesAppName { get; set; }

    public PosOrderStatus Status { get; set; } = PosOrderStatus.Open;

    /// <summary>Σ LineNet (before VAT).</summary>
    public decimal Subtotal { get; set; }
    public decimal Vat { get; set; }
    /// <summary>Σ LineTotal (incl. VAT) — the amount the customer pays (negative on a refund order).</summary>
    public decimal Total { get; set; }
    /// <summary>Snapshot of the company VAT rate (MoneySettings) and of Menu:PricesIncludeVat when the totals were computed.</summary>
    public decimal VatRatePercent { get; set; }
    public bool PricesIncludeVat { get; set; }

    public string? Note { get; set; }

    /// <summary>A refund order: the paid order it refunds (+ the required <see cref="Reason"/>).</summary>
    public int? RefundOfOrderId { get; set; }
    public PosOrder? RefundOf { get; set; }
    /// <summary>Refund reason (refund orders only).</summary>
    public string? Reason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime? UpdatedAt { get; set; }
    public DateTime? PaidAt { get; set; }

    public DateTime? VoidedAt { get; set; }
    public string? VoidedBy { get; set; }
    public string? VoidReason { get; set; }

    public DateTime? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }

    /// <summary>Times the receipt was printed again («نسخة»).</summary>
    public int ReprintCount { get; set; }

    /// <summary>Soft reference to the BranchInventoryDay whose close consumed this order's ingredients (null = not yet).
    /// Written only through IPosConsumptionSource (claim at close, release at reopen).</summary>
    public int? ConsumedInDayId { get; set; }

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<PosOrderLine> Lines { get; set; } = new List<PosOrderLine>();
    public ICollection<PosPayment> Payments { get; set; } = new List<PosPayment>();
}

/// <summary>One line of an order — snapshots of what was sold at what price. Quantity ≥ 1 (negative only on refund orders).</summary>
public class PosOrderLine
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public PosOrder Order { get; set; } = null!;

    public int ProductId { get; set; }
    public int ProductSizeId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductNameEn { get; set; }
    public string SizeName { get; set; } = string.Empty;
    public string? SizeNameEn { get; set; }
    /// <summary>Size factor at sale time (the recipe snapshot is matched by size name; the factor is the fallback).</summary>
    public decimal SizeFactor { get; set; } = 1m;

    public int Quantity { get; set; }
    /// <summary>Effective branch price at sale time (Services/MenuQueries) — gross or net per <see cref="PosOrder.PricesIncludeVat"/>.</summary>
    public decimal UnitPrice { get; set; }
    public decimal LineNet { get; set; }
    public decimal LineVat { get; set; }
    public decimal LineTotal { get; set; }
    /// <summary>The preparation note («حليب بارد»).</summary>
    public string? Note { get; set; }

    /// <summary>Soft reference to the RecipeVersion valid at sale time (the latest with ChangedAt ≤ the sale); null = the
    /// product had no version then (consumption uses the current recipe and flags it).</summary>
    public int? RecipeVersionId { get; set; }

    /// <summary>On a refund order: the original line it refunds.</summary>
    public int? RefundOfLineId { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>One payment of an order (split payments allowed; Σ Amount = Total to be Paid). Cash: Tendered = what the
/// customer handed over, Change = Tendered − Amount. Method = the Sales module's payment methods (ViaApp for app orders).</summary>
public class PosPayment
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public PosOrder Order { get; set; } = null!;
    public SalesPaymentMethod Method { get; set; } = SalesPaymentMethod.Cash;
    public decimal Amount { get; set; }
    public decimal? Tendered { get; set; }
    public decimal? Change { get; set; }
}

/// <summary>The running order number of a branch (PK = BranchId). Only PosOrderService increments it, inside the
/// Serializable transaction that saves the new order (UPDLOCK) — so numbers are gap-free and unique per branch.</summary>
public class PosSequence
{
    public int BranchId { get; set; }
    public int LastNumber { get; set; }
}

/// <summary>Company-wide POS settings (a single row, created on first save): the receipt texts.</summary>
public class PosSettings
{
    public int Id { get; set; }
    public string? ReceiptHeader { get; set; }
    public string? ReceiptFooter { get; set; }
    /// <summary>Printed as «الرقم الضريبي» (optional).</summary>
    public string? TaxNumber { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>«يستخدم نقطة البيع» of a branch (unique BranchId). No row = OFF (every existing branch keeps the manual Sales flow).</summary>
public class PosBranchSetting
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public bool UsesPos { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? UpdatedBy { get; set; }
}

/// <summary>One close of a POS shift by its cashier (a shift returned by the branch manager and closed again gets a new
/// row — history). The Sales shift itself is closed through IPosShiftGateway with the lines derived by IPosShiftTotals.</summary>
public class PosShiftClose
{
    public int Id { get; set; }
    public int SalesShiftEntryId { get; set; }
    public int BranchId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public string CashierUserId { get; set; } = string.Empty;
    public decimal Gross { get; set; }
    public int Orders { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal CountedCash { get; set; }
    /// <summary>Counted − Expected (negative = عجز, positive = زيادة).</summary>
    public decimal Difference { get; set; }
    public string? Note { get; set; }
    public DateTime ClosedAt { get; set; } = DateTime.UtcNow;
    public string ClosedBy { get; set; } = string.Empty;
}
