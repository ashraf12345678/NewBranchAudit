using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Pos.Contracts;

// 2026-12-01: POS («نقطة البيع») — THE boundary of the module. The POS talks to the rest of Raqib ONLY through these
// interfaces, and the rest reads POS data ONLY through IPosConsumptionSource / IPosShiftTotals / IPosBranchSwitch. When
// the POS is extracted into its own application, each interface becomes an HTTP/API client on the other side; nothing
// else has to change (MemoryClaude/pos.md → «Extraction steps»).

// ------------------------------------------------------------------ catalog (adapter over Services/MenuQueries)

public sealed record PosCatalogCategory(int Id, string Name, string? NameEn, int SortOrder);

/// <summary>A size as the branch sells it NOW (effective branch price + availability decided by MenuQueries).</summary>
public sealed record PosSellableSize(int ProductId, int SizeId, string ProductName, string? ProductNameEn, string SizeName, string? SizeNameEn,
    decimal SizeFactor, decimal Price, bool IsAvailable, int SortOrder);

public sealed record PosCatalogProduct(int ProductId, int CategoryId, string Name, string? NameEn, bool HasImage, int SortOrder,
    IReadOnlyList<PosSellableSize> Sizes)
{
    /// <summary>The product can be added when at least one of its sizes is available.</summary>
    public bool IsAvailable => Sizes.Any(s => s.IsAvailable);
}

public sealed record PosCatalogData(IReadOnlyList<PosCatalogCategory> Categories, IReadOnlyList<PosCatalogProduct> Products);

public interface IPosCatalog
{
    /// <summary>The branch menu for the cashier screen: active categories, HQ-active products with their active sizes
    /// (each with the effective branch price and availability).</summary>
    Task<PosCatalogData> ForBranchAsync(int branchId, CancellationToken ct);

    /// <summary>The given sizes as the branch sells them now (missing = unknown size).</summary>
    Task<Dictionary<int, PosSellableSize>> SizesAsync(int branchId, IReadOnlyCollection<int> sizeIds, CancellationToken ct);

    /// <summary>The recipe version valid at <paramref name="atUtc"/> per product (the latest with ChangedAt ≤ it); a product
    /// without one is absent.</summary>
    Task<Dictionary<int, int>> RecipeVersionsAsync(IReadOnlyCollection<int> productIds, DateTime atUtc, CancellationToken ct);

    /// <summary>The product photo (file path + content type) or null — the cashier screen serves it itself (a cashier
    /// holds no menu key). On extraction: an image URL instead.</summary>
    Task<(string Path, string ContentType)?> ProductImageAsync(int productId, CancellationToken ct);
}

// ------------------------------------------------------------------ branch switch

public interface IPosBranchSwitch
{
    /// <summary>«يستخدم نقطة البيع» — default OFF (no row).</summary>
    Task<bool> UsesPosAsync(int branchId, CancellationToken ct = default);

    Task<HashSet<int>> PosBranchIdsAsync(CancellationToken ct = default);

    /// <summary>The branch as the receipt prints it (name, English name, city) — null when unknown.</summary>
    Task<(string Name, string? NameEn, string? City)?> BranchAsync(int branchId, CancellationToken ct = default);
}

// ------------------------------------------------------------------ shift gateway (adapter over the Sales module)

/// <summary>A Sales shift as the POS sees it.</summary>
public sealed record PosShiftInfo(int ShiftEntryId, int BranchId, DateOnly BusinessDate, SalesShift Shift, string CashierUserId,
    SalesShiftStatus Status, SalesEntrySource Source, DateTime OpenedAtUtc, bool DayApproved, DateTime? ReturnedAtUtc, string? ReturnNote,
    string? ReturnedBy)
{
    public bool IsOpen => Status == SalesShiftStatus.Open && !DayApproved;
    /// <summary>Returned by the branch manager and not closed again: no new sales, only void / refund + close again.</summary>
    public bool IsReturned => Status == SalesShiftStatus.Open && ReturnedAtUtc is not null;
    public bool IsPos => Source == SalesEntrySource.Pos;
}

/// <summary>One of the day's three shifts for the free-shift picker (same rules as «تسجيل الشيفت»).</summary>
public sealed record PosShiftChip(SalesShift Shift, bool IsFree, bool IsMine, SalesShiftStatus? Status, string? CashierUserId);

/// <summary>A delivery app the POS may offer (the Sales module's own list).</summary>
public sealed record PosSalesApp(int Id, string Name, string? NameEn, string Color, bool HasRate);

/// <summary>The lines of a POS shift, DERIVED from its paid orders (IPosShiftTotals) — handed to the Sales module as is.</summary>
public sealed record PosShiftLines(
    decimal Gross,
    decimal Tax,
    int Orders,
    int VoidCount,
    decimal VoidAmount,
    IReadOnlyList<(SalesChannel Channel, decimal Amount, int Orders)> Channels,
    IReadOnlyList<(int SalesAppId, decimal Amount, int Orders)> Apps,
    IReadOnlyList<(SalesPaymentMethod Method, decimal Amount, int Orders)> Payments);

public interface IPosShiftGateway
{
    /// <summary>The Sales business day now (SalesBusinessDay).</summary>
    DateOnly BusinessDay();

    Task<PosShiftInfo?> GetAsync(int shiftEntryId, CancellationToken ct);

    /// <summary>Several shifts by id (lists of orders).</summary>
    Task<Dictionary<int, PosShiftInfo>> ShiftsAsync(IReadOnlyCollection<int> shiftEntryIds, CancellationToken ct);

    /// <summary>The POS shifts of a branch on a business day (the manager's filter on «طلبات نقطة البيع»).</summary>
    Task<List<PosShiftInfo>> PosShiftsOfDayAsync(int branchId, DateOnly businessDate, CancellationToken ct);

    /// <summary>The user's OPEN shift on the branch for the current business day (any source), or null.</summary>
    Task<PosShiftInfo?> OpenShiftOfAsync(string userId, int branchId, CancellationToken ct);

    /// <summary>The branch's open POS shifts of the current business day (refunds land on one of them).</summary>
    Task<List<PosShiftInfo>> OpenPosShiftsAsync(int branchId, CancellationToken ct);

    Task<IReadOnlyList<PosShiftChip>> ChipsAsync(int branchId, string userId, CancellationToken ct);

    /// <summary>Opens a free shift of the current business day for the user (Source = Pos). Same rules as «تسجيل الشيفت»:
    /// one cashier per shift, the approved day is locked. Error = an Arabic message (null = done).</summary>
    Task<(PosShiftInfo? Shift, string? Error)> OpenAsync(int branchId, SalesShift shift, string userId, CancellationToken ct);

    /// <summary>Replaces the shift's lines with the derived ones and closes it (the Sales checks must pass, commission
    /// snapshot = SalesCommission with the rate of the day). TRACKED changes only — the caller saves them together with its
    /// own PosShiftClose row in ONE SaveChanges (all-or-nothing). Error = an Arabic message (nothing changed).</summary>
    Task<string?> CloseAsync(int shiftEntryId, string userId, PosShiftLines lines, string? notes, CancellationToken ct);

    Task<IReadOnlyList<PosSalesApp>> AppsAsync(CancellationToken ct);

    /// <summary>The payment methods switched on in the Sales settings, without ViaApp (that one is automatic for app orders).</summary>
    Task<IReadOnlyList<SalesPaymentMethod>> PaymentMethodsAsync(CancellationToken ct);
}

// ------------------------------------------------------------------ what the rest reads from the POS

/// <summary>One sold line for ingredient consumption (paid orders only; refund lines carry negative quantities).</summary>
public sealed record PosSoldLine(int OrderId, int OrderNumber, int ProductId, int ProductSizeId, string ProductName, string SizeName,
    decimal SizeFactor, int Quantity, int? RecipeVersionId, DateOnly BusinessDate);

/// <summary>
/// The day's sold quantities per product size for a branch, consumed by the branch inventory (phase 2 sheet / close).
/// An order belongs to the first inventory day ≥ its BusinessDate that was still open when the order was consumed: the
/// close of day D CLAIMS every paid, not-yet-claimed order with BusinessDate ≤ D (days close in date order, so these are
/// D's own orders plus late orders of days that were already closed); a reopen RELEASES them. Implemented by the POS.
/// </summary>
public interface IPosConsumptionSource
{
    /// <summary>Paid, not-yet-claimed lines with <paramref name="fromDate"/> ≤ BusinessDate ≤ <paramref name="toDate"/>
    /// (fromDate null = no lower bound).</summary>
    Task<List<PosSoldLine>> UnclaimedAsync(int branchId, DateOnly? fromDate, DateOnly toDate, CancellationToken ct);

    /// <summary>Lines already claimed by the inventory day (its frozen breakdown).</summary>
    Task<List<PosSoldLine>> ClaimedByAsync(int inventoryDayId, CancellationToken ct);

    /// <summary>Marks every paid, not-yet-claimed order with BusinessDate ≤ <paramref name="upTo"/> as consumed by the day
    /// (tracked changes — the caller saves inside its Serializable transaction). Returns the number of orders.</summary>
    Task<int> ClaimAsync(int branchId, DateOnly upTo, int inventoryDayId, CancellationToken ct);

    /// <summary>Reopen of the day: its orders become unclaimed again (tracked; the caller saves).</summary>
    Task<int> ReleaseAsync(int inventoryDayId, CancellationToken ct);
}
