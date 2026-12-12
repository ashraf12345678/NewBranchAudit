using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Inventory;

/// <summary>Something a user does to a branch order.</summary>
public enum StockRequestAction
{
    EditDraft,
    Submit,
    Cancel,
    Approve,
    Reject,
    Ship,
    Receive
}

/// <summary>Who performs an action: the ordering branch, or the warehouse.</summary>
public enum StockRequestSide
{
    Branch,
    Warehouse
}

/// <summary>
/// 2026-11-22: Inventory — THE state machine of a branch order («طلب بضاعة») and its line rules (like SalesRules).
/// IStockRequestService asks this class before every change; an action that is not allowed from the current status is
/// refused on the server (400), whatever the page showed.
///   Draft      —EditDraft→ Draft · —Submit→ Submitted · —Cancel→ Cancelled                  (branch)
///   Submitted  —Cancel→ Cancelled (branch) · —Approve→ Approved · —Reject→ Rejected          (warehouse)
///   Approved   —Ship→ Shipped · —Reject→ Rejected                                           (warehouse)
///   Shipped    —Receive→ Received | ReceivedWithDifferences                                 (branch)
///   Received / ReceivedWithDifferences / Rejected / Cancelled = final.
/// </summary>
public static class StockRequestRules
{
    /// <summary>Largest quantity on one line (UOM units).</summary>
    public const decimal MaxQuantity = 1_000_000m;

    private static readonly Dictionary<(StockRequestStatus From, StockRequestAction Action), StockRequestStatus> Transitions = new()
    {
        [(StockRequestStatus.Draft, StockRequestAction.EditDraft)] = StockRequestStatus.Draft,
        [(StockRequestStatus.Draft, StockRequestAction.Submit)] = StockRequestStatus.Submitted,
        [(StockRequestStatus.Draft, StockRequestAction.Cancel)] = StockRequestStatus.Cancelled,
        [(StockRequestStatus.Submitted, StockRequestAction.Cancel)] = StockRequestStatus.Cancelled,
        [(StockRequestStatus.Submitted, StockRequestAction.Approve)] = StockRequestStatus.Approved,
        [(StockRequestStatus.Submitted, StockRequestAction.Reject)] = StockRequestStatus.Rejected,
        [(StockRequestStatus.Approved, StockRequestAction.Ship)] = StockRequestStatus.Shipped,
        [(StockRequestStatus.Approved, StockRequestAction.Reject)] = StockRequestStatus.Rejected,
        [(StockRequestStatus.Shipped, StockRequestAction.Receive)] = StockRequestStatus.Received,
    };

    public static bool CanApply(StockRequestStatus from, StockRequestAction action) => Transitions.ContainsKey((from, action));

    /// <summary>The status after <paramref name="action"/>. Receive → ReceivedWithDifferences when any line differs.
    /// Throws when the transition is not allowed (callers check <see cref="CanApply"/> first).</summary>
    public static StockRequestStatus Next(StockRequestStatus from, StockRequestAction action, bool withDifferences = false)
    {
        if (!Transitions.TryGetValue((from, action), out var next))
            throw new InvalidOperationException($"Stock request: {action} is not allowed from {from}.");
        return next == StockRequestStatus.Received && withDifferences ? StockRequestStatus.ReceivedWithDifferences : next;
    }

    public static StockRequestSide SideOf(StockRequestAction action) => action switch
    {
        StockRequestAction.Approve or StockRequestAction.Reject or StockRequestAction.Ship => StockRequestSide.Warehouse,
        _ => StockRequestSide.Branch
    };

    public static bool IsFinal(StockRequestStatus status) => status is StockRequestStatus.Received
        or StockRequestStatus.ReceivedWithDifferences or StockRequestStatus.Rejected or StockRequestStatus.Cancelled;

    /// <summary>A valid line quantity: ≥ 0, ≤ <see cref="MaxQuantity"/>, at most 3 decimals (the column is decimal(18,3)).</summary>
    public static bool IsValidQuantity(decimal q) => q >= 0 && q <= MaxQuantity && decimal.Round(q, 3) == q;

    /// <summary>Approved ≤ requested and ≤ available (partial approval allowed; 0 = not approved).</summary>
    public static bool IsValidApproved(decimal requested, decimal approved, decimal available) =>
        IsValidQuantity(approved) && approved <= requested && approved <= Math.Max(available, 0);

    /// <summary>Sent ≤ approved (defaults to approved; editable down before shipping).</summary>
    public static bool IsValidSent(decimal approved, decimal sent) => IsValidQuantity(sent) && sent <= approved;

    /// <summary>Received = the usable quantity that arrived: 0 … sent.</summary>
    public static bool IsValidReceived(decimal sent, decimal received) => IsValidQuantity(received) && received <= sent;

    /// <summary>A receipt line «بها فرق»: received ≠ sent, or marked damaged.</summary>
    public static bool HasDifference(decimal sent, decimal received, bool damaged) => damaged || received != sent;

    /// <summary>What the branch asked for and is not coming in this order (shown as «معلّق»; never re-ordered automatically).</summary>
    public static decimal Pending(decimal requested, decimal? approved, decimal? sent) =>
        Math.Max(requested - (sent ?? approved ?? requested), 0);
}

/// <summary>2026-11-22: «Inventory» appsettings.</summary>
public class InventoryOptions
{
    public const string SectionName = "Inventory";

    /// <summary>«طلب إضافي» after this business-time hour:minute shows a warning (never blocks). Default 12:00.</summary>
    public string ExtraOrderCutoff { get; set; } = "12:00";

    public TimeOnly Cutoff => TimeOnly.TryParse(ExtraOrderCutoff, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : new TimeOnly(12, 0);

    /// <summary>True when an Extra order placed at <paramref name="businessNow"/> (AppClock.Now) is after the cutoff.</summary>
    public bool IsAfterExtraCutoff(DateTime businessNow) => TimeOnly.FromDateTime(businessNow) > Cutoff;
}
