using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Inventory;

/// <summary>What the branch typed on one row of «جرد اليوم» (UOM units as in the sheet).</summary>
public sealed record BranchInventoryDraft(
    decimal Sales,
    decimal WastageOverStock,
    decimal WastageOverProduction,
    decimal ExternalDamage,
    decimal InternalDamage,
    decimal Transfer,
    int? TransferToBranchId,
    decimal? Counted,
    string? WastageReason,
    bool NegativeConfirmed)
{
    public decimal TotalWastage => WastageOverStock + WastageOverProduction + ExternalDamage + InternalDamage;
}

/// <summary>The figures of one row (live while the day is open, the snapshot once closed).</summary>
public sealed record BranchInventoryFigures(
    decimal Opening,
    decimal Ordered,
    decimal Received,
    decimal TransferIn,
    decimal Sales,
    decimal WastageOverStock,
    decimal WastageOverProduction,
    decimal ExternalDamage,
    decimal InternalDamage,
    decimal Transfer,
    decimal Closing,
    decimal? Counted,
    decimal? Variance,
    decimal SalesFromRecipes = 0m)
{
    public decimal TotalWastage => WastageOverStock + WastageOverProduction + ExternalDamage + InternalDamage;
    /// <summary>2026-12-01: direct (typed) + recipe-based sales.</summary>
    public decimal TotalSales => Sales + SalesFromRecipes;
}

/// <summary>Why a row of «جرد اليوم» can't be closed (the page shows a localized line per code).</summary>
public enum BranchInventoryRowIssue
{
    InvalidQuantity,
    WastageReasonRequired,
    TransferTargetRequired,
    TransferToOwnBranch,
    TransferTargetWithoutQuantity,
    NegativeClosingNotConfirmed,
    NegativeClosingNotCounted
}

/// <summary>
/// 2026-11-28: Inventory phase 2 — THE formula of the branch daily inventory sheet (one place; the page's JS mirrors
/// <see cref="Closing"/> / <see cref="Variance"/> for the live row only, the server always recomputes):
///   Closing  = Opening + Received − Sales − ΣWastage(4) − Transfer
///   Variance = Counted − Closing   (null when the item was not counted)
/// Received = the day's RequestReceipt + TransferIn movements; Ordered = the requested quantity of the branch orders
/// SUBMITTED that business day (not Draft / Cancelled / Rejected) — both read-only on the sheet. Opening of an open day =
/// the branch ledger balance at the start of that business day (+ that day's OpeningBalance movements, which set the
/// starting point). Deliberate difference from the workbook: at close a CountAdjustment of (Counted − Closing) is posted,
/// so TOMORROW'S OPENING = TODAY'S COUNT (the workbook carries the formula Closing forward and lets drift accumulate);
/// the variance is still reported exactly like the sheet.
/// 2026-12-01 (phase 4): Closing = Opening + Received − (DirectSales + SalesFromRecipes) − ΣWastage(4) − Transfer.
/// «Sales» (typed) now means «مبيعات مباشرة (بدون وصفة)»; SalesFromRecipes = the POS orders × recipes
/// (Application/Menu/RecipeConsumption, read-only). A day closed before phase 4 has SalesFromRecipes null = 0 — unchanged.
/// </summary>
public static class BranchInventoryFormula
{
    public static decimal Closing(decimal opening, decimal received, BranchInventoryDraft d, decimal salesFromRecipes = 0m) =>
        opening + received - d.Sales - salesFromRecipes - d.TotalWastage - d.Transfer;

    public static decimal? Variance(decimal? counted, decimal closing) => counted is decimal c ? c - closing : null;

    public static BranchInventoryFigures Compute(decimal opening, decimal ordered, decimal received, decimal transferIn, BranchInventoryDraft d,
        decimal salesFromRecipes = 0m)
    {
        var closing = Closing(opening, received, d, salesFromRecipes);
        return new BranchInventoryFigures(opening, ordered, received, transferIn, d.Sales, d.WastageOverStock, d.WastageOverProduction,
            d.ExternalDamage, d.InternalDamage, d.Transfer, closing, d.Counted, Variance(d.Counted, closing), salesFromRecipes);
    }

    /// <summary>The CountAdjustment posted at close for a counted item: what brings the ledger balance (after the
    /// day's outflows) to the physical count. Zero = nothing to post.</summary>
    public static decimal CountAdjustment(decimal counted, decimal ledgerBalanceAfterOutflows) => counted - ledgerBalanceAfterOutflows;

    /// <summary>
    /// The close checks of one row (the save of a draft only checks <see cref="BranchInventoryRules.IsValidQuantity"/>):
    /// a wastage reason whenever any wastage &gt; 0; a transfer needs a target branch ≠ own branch (and a target needs a
    /// quantity); a negative closing needs the row's «تأكيد» AND a count (the branch balance can never be negative —
    /// the count adjustment brings it to the physical figure).
    /// </summary>
    public static List<BranchInventoryRowIssue> CloseIssues(BranchInventoryDraft d, decimal closing, int ownBranchId)
    {
        var issues = new List<BranchInventoryRowIssue>();
        if (!BranchInventoryRules.IsValidDraft(d))
            issues.Add(BranchInventoryRowIssue.InvalidQuantity);
        if (d.TotalWastage > 0 && string.IsNullOrWhiteSpace(d.WastageReason))
            issues.Add(BranchInventoryRowIssue.WastageReasonRequired);
        if (d.Transfer > 0 && d.TransferToBranchId is null)
            issues.Add(BranchInventoryRowIssue.TransferTargetRequired);
        if (d.TransferToBranchId == ownBranchId)
            issues.Add(BranchInventoryRowIssue.TransferToOwnBranch);
        if (d.Transfer == 0 && d.TransferToBranchId is not null)
            issues.Add(BranchInventoryRowIssue.TransferTargetWithoutQuantity);
        if (closing < 0)
        {
            if (!d.NegativeConfirmed)
                issues.Add(BranchInventoryRowIssue.NegativeClosingNotConfirmed);
            if (d.Counted is null)
                issues.Add(BranchInventoryRowIssue.NegativeClosingNotCounted);
        }
        return issues;
    }
}

/// <summary>
/// 2026-11-28: Inventory phase 2 — the day rules of «جرد اليوم» (like SalesRules / StockRequestRules):
///   • only an Open day is edited / closed; a Closed day is read-only;
///   • days close IN DATE ORDER: a day closes only when every earlier day since the branch's first inventory day is
///     closed (a day nobody opened counts as open and shows in «أيام مفتوحة»);
///   • no future day; only the branch's LATEST closed day may be reopened (later snapshots never go stale), and not
///     when a transfer it sent was already confirmed by the receiving branch;
///   • a movement for a branch/day that is already Closed is posted to the NEXT open business day (IStockLedgerService),
///     so a closed snapshot never changes.
/// </summary>
public static class BranchInventoryRules
{
    public const int MaxReasonLength = 300;
    public const int MaxNoteLength = 500;

    public static bool IsValidQuantity(decimal q) => StockRequestRules.IsValidQuantity(q);

    public static bool IsValidDraft(BranchInventoryDraft d) =>
        IsValidQuantity(d.Sales) && IsValidQuantity(d.WastageOverStock) && IsValidQuantity(d.WastageOverProduction)
        && IsValidQuantity(d.ExternalDamage) && IsValidQuantity(d.InternalDamage) && IsValidQuantity(d.Transfer)
        && (d.Counted is null || IsValidQuantity(d.Counted.Value));

    public static bool CanEdit(BranchInventoryDayStatus status) => status == BranchInventoryDayStatus.Open;

    /// <summary>The day may be opened / typed on: not in the future (business day).</summary>
    public static bool IsNotFuture(DateOnly day, DateOnly businessToday) => day <= businessToday;

    /// <summary>Close: the day is Open and no earlier day since <paramref name="branchStart"/> is still open.
    /// <paramref name="firstOpenDay"/> = the earliest day ≥ branchStart that is not Closed (null = none).</summary>
    public static bool CanClose(BranchInventoryDayStatus status, DateOnly day, DateOnly? firstOpenDay) =>
        status == BranchInventoryDayStatus.Open && (firstOpenDay is null || firstOpenDay.Value >= day);

    /// <summary>Reopen: Closed, the branch's latest closed day, and no transfer of that day already confirmed.</summary>
    public static bool CanReopen(BranchInventoryDayStatus status, DateOnly day, DateOnly? latestClosedDay, bool anyTransferConfirmed) =>
        status == BranchInventoryDayStatus.Closed && latestClosedDay == day && !anyTransferConfirmed;

    /// <summary>The movement type of each typed outflow (sign −).</summary>
    public static IEnumerable<(StockMovementType Type, decimal Quantity)> Outflows(BranchInventoryDraft d)
    {
        yield return (StockMovementType.BranchSale, d.Sales);
        yield return (StockMovementType.WastageOverStock, d.WastageOverStock);
        yield return (StockMovementType.WastageOverProduction, d.WastageOverProduction);
        yield return (StockMovementType.ExternalDamage, d.ExternalDamage);
        yield return (StockMovementType.InternalDamage, d.InternalDamage);
        yield return (StockMovementType.TransferOut, d.Transfer);
    }

    /// <summary>The movement types a day close posts (and a reopen reverses).</summary>
    public static readonly StockMovementType[] DayTypes =
    {
        StockMovementType.BranchSale, StockMovementType.WastageOverStock, StockMovementType.WastageOverProduction,
        StockMovementType.ExternalDamage, StockMovementType.InternalDamage, StockMovementType.TransferOut, StockMovementType.CountAdjustment
    };
}

/// <summary>Something done to a transfer between branches.</summary>
public enum StockTransferAction
{
    /// <summary>The sender's day close (re)sends it.</summary>
    Send,
    Receive,
    /// <summary>The sender's day was reopened before the receiver confirmed.</summary>
    Cancel
}

/// <summary>
/// 2026-11-28: THE state machine of a transfer between branches (like StockRequestRules):
///   Sent      —Receive→ Received | ReceivedWithDifferences (receiver) · —Cancel→ Cancelled (sender's day reopened)
///   Cancelled —Send→ Sent (the sender's next close re-sends the same transfer)
///   Received / ReceivedWithDifferences = final. Line rules = the order-receipt rules (StockRequestRules).
/// </summary>
public static class StockTransferRules
{
    private static readonly Dictionary<(StockTransferStatus From, StockTransferAction Action), StockTransferStatus> Transitions = new()
    {
        [(StockTransferStatus.Sent, StockTransferAction.Receive)] = StockTransferStatus.Received,
        [(StockTransferStatus.Sent, StockTransferAction.Cancel)] = StockTransferStatus.Cancelled,
        [(StockTransferStatus.Sent, StockTransferAction.Send)] = StockTransferStatus.Sent,
        [(StockTransferStatus.Cancelled, StockTransferAction.Send)] = StockTransferStatus.Sent,
    };

    public static bool CanApply(StockTransferStatus from, StockTransferAction action) => Transitions.ContainsKey((from, action));

    public static StockTransferStatus Next(StockTransferStatus from, StockTransferAction action, bool withDifferences = false)
    {
        if (!Transitions.TryGetValue((from, action), out var next))
            throw new InvalidOperationException($"Stock transfer: {action} is not allowed from {from}.");
        return next == StockTransferStatus.Received && withDifferences ? StockTransferStatus.ReceivedWithDifferences : next;
    }

    public static bool IsConfirmed(StockTransferStatus s) => s is StockTransferStatus.Received or StockTransferStatus.ReceivedWithDifferences;
}
