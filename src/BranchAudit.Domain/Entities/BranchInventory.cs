using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-11-28: Inventory phase 2 — «جرد اليوم»: one branch × one business day (unique BranchId + BusinessDate; business
/// day = the Sales rule, Application/Sales/SalesBusinessDay). While Open, its entries are a DRAFT; Close (one
/// Serializable transaction, BranchInventoryService) posts the day's movements and writes the snapshot on every entry.
/// Closed = read-only; reopen (UnlockBranchInventoryDay, reason) reverses the day's movements with linked reversals and
/// logs a <see cref="BranchInventoryDayReopen"/>. Days close in date order; only the latest closed day may be reopened.
/// </summary>
public class BranchInventoryDay : BaseEntity
{
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public DateOnly BusinessDate { get; set; }
    public BranchInventoryDayStatus Status { get; set; } = BranchInventoryDayStatus.Open;

    public DateTime? ClosedAt { get; set; }
    public string? ClosedBy { get; set; }
    /// <summary>Items not counted at the (last) close — shown on «سجل الجرد».</summary>
    public int UncountedAtClose { get; set; }

    /// <summary>Concurrency token: a second close / reopen at the same time fails (409).</summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<BranchInventoryEntry> Entries { get; set; } = new List<BranchInventoryEntry>();
    public ICollection<BranchInventoryDayReopen> Reopens { get; set; } = new List<BranchInventoryDayReopen>();
}

/// <summary>One reopen of a closed day (who, when, the required reason). Never deleted.</summary>
public class BranchInventoryDayReopen
{
    public int Id { get; set; }
    public int DayId { get; set; }
    public BranchInventoryDay Day { get; set; } = null!;
    public DateTime ReopenedAt { get; set; } = DateTime.UtcNow;
    public string ReopenedBy { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// One item on a day (unique DayId + ItemId). All quantities decimal(18,3) in the item's UOM unit as in the sheet.
/// DRAFT fields (typed by the branch while the day is Open): Sales, the four wastages, Transfer (+ target branch),
/// CountedQty (optional), WastageReason, Note, NegativeConfirmed. SNAPSHOT fields (Snap*) are written at close
/// (Application/Inventory/BranchInventoryFormula) and are null while the day is open; a closed day's snapshot never
/// changes (later movements go to the next business day), except through an explicit reopen.
/// </summary>
public class BranchInventoryEntry
{
    public int Id { get; set; }
    public int DayId { get; set; }
    public BranchInventoryDay Day { get; set; } = null!;
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;

    // ---- draft (typed) ----
    public decimal Sales { get; set; }
    /// <summary>Phase 2: always Manual (EXTENSION POINT phase 4: recipe-based sales).</summary>
    public BranchSalesSource SalesSource { get; set; } = BranchSalesSource.Manual;
    public decimal WastageOverStock { get; set; }
    public decimal WastageOverProduction { get; set; }
    public decimal ExternalDamage { get; set; }
    public decimal InternalDamage { get; set; }
    public decimal TransferQty { get; set; }
    public int? TransferToBranchId { get; set; }
    public Branch? TransferToBranch { get; set; }
    /// <summary>The physical count («Stock On Hand»); null = not counted.</summary>
    public decimal? CountedQty { get; set; }
    public string? WastageReason { get; set; }
    public string? Note { get; set; }
    /// <summary>«تأكيد» of a negative closing on this row (a negative closing also needs a count).</summary>
    public bool NegativeConfirmed { get; set; }

    // ---- snapshot (written at close) ----
    /// <summary>2026-12-01 (phase 4): ingredients consumed by the day's POS orders (Application/Menu/RecipeConsumption), in
    /// the item's stock unit. Computed live while the day is Open; frozen here at close. Null = a day closed before phase 4
    /// (or nothing from recipes) — read as 0; history is never rewritten.</summary>
    public decimal? SalesFromRecipes { get; set; }
    public decimal? SnapOpening { get; set; }
    public decimal? SnapOrdered { get; set; }
    /// <summary>Everything received that day = order receipts + <see cref="SnapTransferIn"/>.</summary>
    public decimal? SnapReceived { get; set; }
    /// <summary>The part of <see cref="SnapReceived"/> that came from other branches.</summary>
    public decimal? SnapTransferIn { get; set; }
    public decimal? SnapClosing { get; set; }
    /// <summary>Counted − Closing; null when not counted.</summary>
    public decimal? SnapVariance { get; set; }

    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>
/// 2026-11-28: the minimum stock of one item at one branch (unique BranchId + ItemId). Null MinQty = use
/// <see cref="InventoryItem.DefaultBranchMinQty"/>. Feeds «طلب بضاعة» (رصيد الفرع / الحد الأدنى / الحالة) and the
/// BranchHome card.
/// </summary>
public class BranchItemMinimum
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;
    public decimal? MinQty { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string? UpdatedBy { get; set; }
}

/// <summary>
/// 2026-11-28: a transfer between branches («تحويل», number TRF-#### = Id). Created / updated — ONE per (sender day,
/// target branch) — when the sender closes its day (TransferOut posted then); the receiving branch confirms on
/// «تحويلات واردة» (TransferIn of the received quantity). Status only through StockTransferService +
/// Application/Inventory/StockTransferRules.
/// </summary>
public class StockTransfer : BaseEntity
{
    public string Number { get; set; } = string.Empty;
    public int FromBranchId { get; set; }
    public Branch FromBranch { get; set; } = null!;
    public int ToBranchId { get; set; }
    public Branch ToBranch { get; set; } = null!;
    /// <summary>The sender's «جرد اليوم» that created it.</summary>
    public int SourceDayId { get; set; }
    public BranchInventoryDay SourceDay { get; set; } = null!;
    public DateOnly BusinessDate { get; set; }
    public StockTransferStatus Status { get; set; } = StockTransferStatus.Sent;

    public DateTime? SentAt { get; set; }
    public string? SentBy { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public string? ReceivedBy { get; set; }
    public string? ReceiptNote { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }

    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<StockTransferLine> Lines { get; set; } = new List<StockTransferLine>();
    public ICollection<StockTransferAttachment> Attachments { get; set; } = new List<StockTransferAttachment>();
}

/// <summary>One item of a transfer (unique TransferId + ItemId): Sent by the sender's sheet; Received (0 … sent) +
/// Note / IsDamaged by the receiver — the same rules as an order receipt (StockRequestRules).</summary>
public class StockTransferLine
{
    public int Id { get; set; }
    public int TransferId { get; set; }
    public StockTransfer Transfer { get; set; } = null!;
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;
    public decimal Sent { get; set; }
    public decimal? Received { get; set; }
    public string? Note { get; set; }
    public bool IsDamaged { get; set; }
}

/// <summary>A receipt photo of a transfer (private storage folder «inventory», like StockRequestAttachment). Soft delete.</summary>
public class StockTransferAttachment : BaseEntity
{
    public int TransferId { get; set; }
    public StockTransfer Transfer { get; set; } = null!;
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string UploadedByUserId { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
}
