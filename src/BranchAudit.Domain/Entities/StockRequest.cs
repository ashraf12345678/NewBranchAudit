using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-11-22: Inventory — «طلب بضاعة»: a branch orders goods from the main warehouse. Number «REQ-0001» (= Id, set on
/// creation). Status changes ONLY through IStockRequestService, which asks Application/Inventory/StockRequestRules.
/// CreatedBy/At (BaseEntity) = who started the draft; each step keeps who/when.
/// </summary>
public class StockRequest : BaseEntity
{
    public string Number { get; set; } = string.Empty;

    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    /// <summary>The warehouse it is ordered from (phase 1: always the main warehouse — multi-warehouse extension point).</summary>
    public int FromLocationId { get; set; }
    public StockLocation FromLocation { get; set; } = null!;

    public StockRequestKind Kind { get; set; } = StockRequestKind.Regular;
    public StockRequestStatus Status { get; set; } = StockRequestStatus.Draft;
    public StockRequestPriority Priority { get; set; } = StockRequestPriority.Normal;

    /// <summary>«مطلوب وصوله قبل».</summary>
    public DateOnly? NeededBy { get; set; }
    /// <summary>«ملاحظات للمخزن» (the branch's note).</summary>
    public string? Notes { get; set; }

    public DateTime? SubmittedAt { get; set; }
    public string? SubmittedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ShippedAt { get; set; }
    public string? ShippedBy { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public string? ReceivedBy { get; set; }
    /// <summary>The branch's general note on the receipt.</summary>
    public string? ReceiptNote { get; set; }
    public DateTime? RejectedAt { get; set; }
    public string? RejectedBy { get; set; }
    public string? RejectReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelledBy { get; set; }

    /// <summary>Concurrency token: two people acting on the same order at once — the second save fails (rowversion).</summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<StockRequestLine> Lines { get; set; } = new List<StockRequestLine>();
    public ICollection<StockRequestAttachment> Attachments { get; set; } = new List<StockRequestAttachment>();
}

/// <summary>
/// One item of a branch order (unique per request + item). Requested by the branch; Approved by the warehouse manager
/// (≤ requested, ≤ available — partial allowed, the rest stays visible as pending); Sent (defaults to Approved, editable
/// before shipping, ≤ Approved); Received by the branch (pre-filled with Sent) + Note / IsDamaged.
/// </summary>
public class StockRequestLine
{
    public int Id { get; set; }
    public int StockRequestId { get; set; }
    public StockRequest StockRequest { get; set; } = null!;
    public int ItemId { get; set; }
    public InventoryItem Item { get; set; } = null!;

    public decimal Requested { get; set; }
    public decimal? Approved { get; set; }
    public decimal? Sent { get; set; }
    public decimal? Received { get; set; }

    public string? Note { get; set; }
    public bool IsDamaged { get; set; }
}

/// <summary>A file on a branch order (private storage folder «inventory»); Receipt photos are required when a received
/// line differs from what was sent or is damaged. Soft delete.</summary>
public class StockRequestAttachment : BaseEntity
{
    public int StockRequestId { get; set; }
    public StockRequest StockRequest { get; set; } = null!;
    public StockAttachmentPurpose Purpose { get; set; } = StockAttachmentPurpose.Request;
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string UploadedByUserId { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
}
