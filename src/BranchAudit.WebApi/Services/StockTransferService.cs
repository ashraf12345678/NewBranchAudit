using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public interface IStockTransferService
{
    /// <summary>Inside the sender's day-close transaction: creates or re-sends ONE transfer per target branch with these
    /// lines (itemId → qty), saved so each gets its Id / TRF number. Returns target branch → transfer.</summary>
    Task<Dictionary<int, StockTransfer>> SendFromDayAsync(BranchInventoryDay day, IReadOnlyDictionary<int, Dictionary<int, decimal>> linesByTarget,
        string userId, CancellationToken ct);

    /// <summary>Inside the reopen transaction: true when a transfer of this day was already confirmed (reopen refused).</summary>
    Task<bool> AnyConfirmedForDayAsync(int dayId, CancellationToken ct);

    /// <summary>Inside the reopen transaction: cancels the day's pending (Sent) transfers. Returns them.</summary>
    Task<List<StockTransfer>> CancelForDayAsync(int dayId, string userId, CancellationToken ct);

    /// <summary>After commit: notify each receiving branch's ConfirmStockTransfer actors.</summary>
    Task NotifySentAsync(IEnumerable<StockTransfer> transfers, string excludeUserId, CancellationToken ct);

    /// <summary>After commit: tell each receiving branch the transfer was withdrawn (sender's day reopened).</summary>
    Task NotifyCancelledAsync(IEnumerable<StockTransfer> transfers, string excludeUserId, CancellationToken ct);

    Task<StockResult> ReceiveAsync(ClaimsPrincipal user, int id, StockTransferReceiveInput input, IReadOnlyList<IFormFile> photos, CancellationToken ct);
}

/// <summary>
/// 2026-11-28: Inventory phase 2 — THE only place a transfer between branches changes (state machine
/// Application/Inventory/StockTransferRules). Sent by the sender's day close (BranchInventoryService, TransferOut posted
/// there), withdrawn by a reopen of that day (Cancelled; re-sent by the next close), received by the receiving branch
/// (ConfirmStockTransfer on that branch; TransferIn of the received quantity through IStockLedgerService). Receipt rules =
/// the order receipt: received 0 … sent; a difference or damage needs at least one photo; any difference →
/// ReceivedWithDifferences + a notification to the sender. Notifications are stored in Arabic.
/// </summary>
public class StockTransferService : IStockTransferService
{
    public const int MaxAttachments = 10;
    private const string AttachmentFolder = "inventory";

    private readonly IApplicationDbContext _context;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IHierarchyResolver _hierarchy;
    private readonly IStockLedgerService _ledger;
    private readonly ITaskAttachmentService _uploads;
    private readonly INotificationService _notifications;
    private readonly ILogger<StockTransferService> _logger;

    public StockTransferService(IApplicationDbContext context, IAuthorizationService authorization, IOrgScopeService scope,
        IHierarchyResolver hierarchy, IStockLedgerService ledger, ITaskAttachmentService uploads, INotificationService notifications,
        ILogger<StockTransferService> logger)
    {
        _context = context;
        _authorization = authorization;
        _scope = scope;
        _hierarchy = hierarchy;
        _ledger = ledger;
        _uploads = uploads;
        _notifications = notifications;
        _logger = logger;
    }

    /// <summary>«TRF-0042» (4 digits minimum).</summary>
    public static string NumberFor(int id) => "TRF-" + id.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<Dictionary<int, StockTransfer>> SendFromDayAsync(BranchInventoryDay day,
        IReadOnlyDictionary<int, Dictionary<int, decimal>> linesByTarget, string userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var existing = await _context.StockTransfers.Include(t => t.Lines).Where(t => t.SourceDayId == day.Id).ToListAsync(ct);
        var result = new Dictionary<int, StockTransfer>();
        foreach (var (target, lines) in linesByTarget)
        {
            var transfer = existing.FirstOrDefault(t => t.ToBranchId == target);
            if (transfer is null)
            {
                transfer = new StockTransfer
                {
                    Number = "TMP-" + Guid.NewGuid().ToString("N")[..12], FromBranchId = day.BranchId, ToBranchId = target,
                    SourceDayId = day.Id, BusinessDate = day.BusinessDate, CreatedAt = now, CreatedBy = userId
                };
                _context.StockTransfers.Add(transfer);
            }
            else
            {
                if (!StockTransferRules.CanApply(transfer.Status, StockTransferAction.Send))
                    throw new InvalidOperationException($"Transfer {transfer.Number} can't be re-sent from {transfer.Status}.");
                transfer.Status = StockTransferRules.Next(transfer.Status, StockTransferAction.Send);
                transfer.CancelledAt = null;
                transfer.CancelledBy = null;
                transfer.UpdatedAt = now;
                transfer.UpdatedBy = userId;
                foreach (var old in transfer.Lines.ToList())
                {
                    transfer.Lines.Remove(old);
                    _context.StockTransferLines.Remove(old);
                }
            }
            transfer.SentAt = now;
            transfer.SentBy = userId;
            foreach (var (itemId, qty) in lines)
                transfer.Lines.Add(new StockTransferLine { ItemId = itemId, Sent = qty });
            result[target] = transfer;
        }

        await _context.SaveChangesAsync(ct);
        foreach (var t in result.Values.Where(t => t.Number.StartsWith("TMP-", StringComparison.Ordinal)))
            t.Number = NumberFor(t.Id);
        await _context.SaveChangesAsync(ct);
        return result;
    }

    public Task<bool> AnyConfirmedForDayAsync(int dayId, CancellationToken ct) =>
        _context.StockTransfers.AnyAsync(t => t.SourceDayId == dayId
            && (t.Status == StockTransferStatus.Received || t.Status == StockTransferStatus.ReceivedWithDifferences), ct);

    public async Task<List<StockTransfer>> CancelForDayAsync(int dayId, string userId, CancellationToken ct)
    {
        var pending = await _context.StockTransfers.Where(t => t.SourceDayId == dayId && t.Status == StockTransferStatus.Sent).ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var t in pending)
        {
            t.Status = StockTransferRules.Next(t.Status, StockTransferAction.Cancel);
            t.CancelledAt = now;
            t.CancelledBy = userId;
        }
        return pending;
    }

    public async Task NotifySentAsync(IEnumerable<StockTransfer> transfers, string excludeUserId, CancellationToken ct)
    {
        foreach (var t in transfers)
        {
            var from = await BranchNameAsync(t.FromBranchId, ct);
            await NotifyBranchAsync(t.ToBranchId, Policies.ConfirmStockTransfer, t.Id,
                $"تحويل وارد {t.Number} من {from} — {t.Lines.Count} صنف. أكّد الاستلام أول ما يوصل.", excludeUserId, ct);
        }
    }

    public async Task NotifyCancelledAsync(IEnumerable<StockTransfer> transfers, string excludeUserId, CancellationToken ct)
    {
        foreach (var t in transfers)
        {
            var from = await BranchNameAsync(t.FromBranchId, ct);
            await NotifyBranchAsync(t.ToBranchId, Policies.ConfirmStockTransfer, t.Id,
                $"التحويل {t.Number} من {from} اتسحب مؤقتًا (يوم الجرد بتاعه اتفتح للتعديل) — متأكدش استلامه لحد ما يتبعت تاني.", excludeUserId, ct);
        }
    }

    public async Task<StockResult> ReceiveAsync(ClaimsPrincipal user, int id, StockTransferReceiveInput input, IReadOnlyList<IFormFile> photos, CancellationToken ct)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var peek = await _context.StockTransfers.AsNoTracking().Where(t => t.Id == id).Select(t => new { t.ToBranchId }).FirstOrDefaultAsync(ct);
        if (peek is null)
            return StockResult.NotFound();
        if (!await CoversBranchAsync(user, Policies.ConfirmStockTransfer, peek.ToBranchId))
            return StockResult.Forbidden();

        var transfer = await _context.StockTransfers.Include(t => t.Lines).ThenInclude(l => l.Item).Include(t => t.Attachments)
            .FirstOrDefaultAsync(t => t.Id == id, ct);
        if (transfer is null)
            return StockResult.NotFound();
        if (!StockTransferRules.CanApply(transfer.Status, StockTransferAction.Receive))
            return StockResult.NotAllowed(UiText.T("التحويل ده اتأكد استلامه قبل كده أو اتسحب."));

        var errors = new List<string>();
        var anyDifference = false;
        foreach (var line in transfer.Lines)
        {
            var r = input.Received.TryGetValue(line.Id, out var v) && v is decimal d ? d : line.Sent;
            var damaged = input.Damaged.TryGetValue(line.Id, out var dm) && dm;
            var note = input.Note.TryGetValue(line.Id, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : null;
            if (!StockRequestRules.IsValidReceived(line.Sent, r))
                errors.Add(UiText.T("«{0}»: المستلم لازم يكون بين 0 و{1} (المبعوت).", InventoryText.ItemName(line.Item), InventoryText.Qty(line.Sent)));
            if (note?.Length > 500)
                errors.Add(UiText.T("ملاحظة «{0}» أطول من 500 حرف.", InventoryText.ItemName(line.Item)));
            line.Received = r;
            line.IsDamaged = damaged;
            line.Note = note;
            anyDifference |= StockRequestRules.HasDifference(line.Sent, r, damaged);
        }
        var receiptNote = string.IsNullOrWhiteSpace(input.ReceiptNote) ? null : input.ReceiptNote.Trim();
        if (receiptNote?.Length > 1000)
            errors.Add(UiText.T("الملاحظات أطول من 1000 حرف."));
        var existingPhotos = transfer.Attachments.Count(a => a.IsActive);
        if (photos.Count > 0)
        {
            if (existingPhotos + photos.Count > MaxAttachments)
                errors.Add(UiText.T("أقصى عدد {0} ملفات للطلب.", MaxAttachments));
            else if (await _uploads.ValidateAsync(photos, StockRequestService.PhotoExtensions, UiText.T("صور بس")) is string bad)
                errors.Add(bad);
        }
        if (anyDifference && photos.Count == 0 && existingPhotos == 0)
            errors.Add(UiText.T("فيه فرق أو صنف تالف — لازم ترفق صورة واحدة على الأقل."));
        if (errors.Count > 0)
            return StockResult.Invalid(errors.Distinct().ToList());

        var stored = photos.Count > 0 ? await _uploads.StoreFilesAsync(photos, AttachmentFolder, ct) : new List<StoredUpload>();
        var now = DateTime.UtcNow;
        await using var tx = await _ledger.BeginAsync(ct);
        try
        {
            var location = await _ledger.BranchLocationIdAsync(transfer.ToBranchId, ct);
            await _ledger.PostAsync(transfer.Lines.Where(l => l.Received > 0)
                .Select(l => new StockPosting(l.ItemId, location, l.Received!.Value, StockMovementType.TransferIn,
                    Note: l.Note, Reference: transfer.Number, StockTransferId: transfer.Id)).ToList(), userId, ct);

            foreach (var f in stored)
                transfer.Attachments.Add(new StockTransferAttachment
                {
                    FilePath = f.Key, FileName = f.FileName, ContentType = f.ContentType, SizeBytes = f.SizeBytes,
                    UploadedByUserId = userId, CreatedAt = now, CreatedBy = userId
                });
            transfer.Status = StockTransferRules.Next(transfer.Status, StockTransferAction.Receive, anyDifference);
            transfer.ReceivedAt = now;
            transfer.ReceivedBy = userId;
            transfer.ReceiptNote = receiptNote;
            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is DbUpdateException || ex is Microsoft.Data.SqlClient.SqlException { Number: 1205 }
                                   || ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 1205 })
        {
            _logger.LogWarning(ex, "Stock transfer {Id}: concurrent change, rolled back", id);
            return StockResult.Conflict();
        }

        if (anyDifference)
        {
            var to = await BranchNameAsync(transfer.ToBranchId, ct);
            await NotifyBranchAsync(transfer.FromBranchId, Policies.EnterBranchInventory, transfer.Id,
                $"التحويل {transfer.Number} اتستلم في {to} بفروقات — {transfer.Lines.Count(l => StockRequestRules.HasDifference(l.Sent, l.Received ?? 0, l.IsDamaged))} صنف فيه فرق أو تالف.",
                userId, ct);
        }
        return StockResult.Done(transfer.Id, anyDifference
            ? UiText.T("تم تأكيد استلام التحويل {0} بفروقات — الفرع المرسل وصله إشعار.", transfer.Number)
            : UiText.T("تم تأكيد استلام التحويل {0} وإضافة الكميات لرصيد الفرع.", transfer.Number));
    }

    // ===================================================================== helpers

    private async Task<bool> CoversBranchAsync(ClaimsPrincipal user, string key, int branchId) =>
        (await _authorization.AuthorizeAsync(user, key)).Succeeded && (await _scope.ScopeAsync(user, key)).AllowsBranch(branchId);

    private async Task<string> BranchNameAsync(int branchId, CancellationToken ct) =>
        await _context.Branches.AsNoTracking().Where(b => b.Id == branchId).Select(b => b.Name).FirstOrDefaultAsync(ct) ?? string.Empty;

    private async Task NotifyBranchAsync(int branchId, string key, int transferId, string message, string excludeUserId, CancellationToken ct)
    {
        try
        {
            var actors = await _hierarchy.BranchActorsAsync(branchId, key);
            var items = actors.Where(u => u.Id != excludeUserId).Select(u => (u.Id, message, transferId)).ToList();
            await _notifications.NotifyManyAsync(items, NotificationEntityType.StockTransfer, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not notify branch {BranchId} about stock transfer {Id}", branchId, transferId);
        }
    }
}
