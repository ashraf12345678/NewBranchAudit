using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services;

/// <summary>The outcome of one order action. Status: 200 ok · 400 not allowed now / invalid · 403 out of scope ·
/// 404 unknown · 409 someone else changed it first. Errors = Arabic (localized) lines for the page.</summary>
public sealed class StockResult
{
    public int Status { get; private init; } = 200;
    public List<string> Errors { get; private init; } = new();
    public int? Id { get; private init; }
    public string? Message { get; private init; }
    public bool Ok => Status == 200 && Errors.Count == 0;

    public static StockResult Done(int id, string message) => new() { Id = id, Message = message };
    public static StockResult Invalid(List<string> errors) => new() { Status = 400, Errors = errors };
    public static StockResult NotAllowed(string error) => new() { Status = 400, Errors = new() { error } };
    public static StockResult Forbidden() => new() { Status = 403 };
    public static StockResult NotFound() => new() { Status = 404 };
    public static StockResult Conflict() => new() { Status = 409, Errors = new() { UiText.T("الطلب اتغيّر من شوية من حساب تاني — حدّث الصفحة وجرّب تاني.") } };
}

public interface IStockRequestService
{
    /// <summary>What the user may do on this order right now.</summary>
    Task<StockRequestAccess> AccessAsync(ClaimsPrincipal user, StockRequest request);

    /// <summary>Active branches in the user's scope of <paramref name="permissionKey"/> (id + name), by name.</summary>
    Task<List<OptionItem>> BranchesForAsync(ClaimsPrincipal user, string permissionKey, CancellationToken ct);

    Task<StockResult> SaveAsync(ClaimsPrincipal user, StockRequestInput input, IReadOnlyList<IFormFile> files, CancellationToken ct);
    Task<StockResult> CancelAsync(ClaimsPrincipal user, int id, CancellationToken ct);
    Task<StockResult> ApproveAsync(ClaimsPrincipal user, int id, Dictionary<int, decimal?> approved, CancellationToken ct);
    Task<StockResult> RejectAsync(ClaimsPrincipal user, int id, string? reason, CancellationToken ct);
    Task<StockResult> ShipAsync(ClaimsPrincipal user, int id, Dictionary<int, decimal?> sent, CancellationToken ct);
    Task<StockResult> ReceiveAsync(ClaimsPrincipal user, int id, ReceiveInput input, IReadOnlyList<IFormFile> photos, CancellationToken ct);
}

/// <summary>
/// 2026-11-22: Inventory — THE only place a branch order changes. Every action: permission + branch scope (per key,
/// IOrgScopeService — never a role) → StockRequestRules.CanApply (status) → line rules → save. Stock moves only through
/// IStockLedgerService (ship = − warehouse, receive = + branch location) inside its Serializable transaction; the order's
/// RowVersion makes a second concurrent action fail (409) instead of applying twice. Notifications (stored Arabic):
/// submitted → FulfillStockRequests holders; shipped → the branch's ConfirmStockReceipt actors; received with differences →
/// FulfillStockRequests holders; rejected → the branch's CreateStockRequests actors.
/// Not built (extension points): tickets from receipt differences, an automatic follow-up order for the pending rest,
/// stock reservation between approval and shipping (approval checks the quantity on hand only).
/// </summary>
public class StockRequestService : IStockRequestService
{
    public const int MaxAttachments = 10;
    private const string AttachmentFolder = "inventory";
    public static readonly string[] RequestFileExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".pdf" };
    public static readonly string[] PhotoExtensions = { ".jpg", ".jpeg", ".png", ".webp" };

    private readonly IApplicationDbContext _context;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IHierarchyResolver _hierarchy;
    private readonly IStockLedgerService _ledger;
    private readonly ITaskAttachmentService _uploads;
    private readonly INotificationService _notifications;
    private readonly InventoryOptions _options;
    private readonly ILogger<StockRequestService> _logger;

    public StockRequestService(IApplicationDbContext context, IAuthorizationService authorization, IOrgScopeService scope,
        IHierarchyResolver hierarchy, IStockLedgerService ledger, ITaskAttachmentService uploads, INotificationService notifications,
        IOptions<InventoryOptions> options, ILogger<StockRequestService> logger)
    {
        _context = context;
        _authorization = authorization;
        _scope = scope;
        _hierarchy = hierarchy;
        _ledger = ledger;
        _uploads = uploads;
        _notifications = notifications;
        _options = options.Value;
        _logger = logger;
    }

    private static string UserIdOf(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    private async Task<bool> HoldsAsync(ClaimsPrincipal user, string key) => (await _authorization.AuthorizeAsync(user, key)).Succeeded;

    private async Task<bool> CoversBranchAsync(ClaimsPrincipal user, string key, int branchId) =>
        await HoldsAsync(user, key) && (await _scope.ScopeAsync(user, key)).AllowsBranch(branchId);

    // ===================================================================== access

    public async Task<StockRequestAccess> AccessAsync(ClaimsPrincipal user, StockRequest r)
    {
        var warehouse = await HoldsAsync(user, Policies.FulfillStockRequests);
        var create = await CoversBranchAsync(user, Policies.CreateStockRequests, r.BranchId);
        var confirm = await CoversBranchAsync(user, Policies.ConfirmStockReceipt, r.BranchId);
        var viewAll = await CoversBranchAsync(user, Policies.ViewAllStockRequests, r.BranchId);
        return new StockRequestAccess
        {
            // a draft is the branch's own business until it is sent
            CanView = create || confirm || ((warehouse || viewAll) && r.Status != StockRequestStatus.Draft),
            CanEdit = create && StockRequestRules.CanApply(r.Status, StockRequestAction.EditDraft),
            CanCancel = create && StockRequestRules.CanApply(r.Status, StockRequestAction.Cancel),
            CanApprove = warehouse && StockRequestRules.CanApply(r.Status, StockRequestAction.Approve),
            CanReject = warehouse && StockRequestRules.CanApply(r.Status, StockRequestAction.Reject),
            CanShip = warehouse && StockRequestRules.CanApply(r.Status, StockRequestAction.Ship),
            CanReceive = confirm && StockRequestRules.CanApply(r.Status, StockRequestAction.Receive),
            IsWarehouse = warehouse
        };
    }

    public async Task<List<OptionItem>> BranchesForAsync(ClaimsPrincipal user, string permissionKey, CancellationToken ct)
    {
        if (!await HoldsAsync(user, permissionKey))
            return new List<OptionItem>();
        var spec = await _scope.ScopeAsync(user, permissionKey);
        var q = _context.Branches.AsNoTracking().Where(b => b.IsActive);
        if (!spec.IsAll)
        {
            var ids = spec.BranchIds;
            q = q.Where(b => ids.Contains(b.Id));
        }
        var english = UiLanguage.IsEnglish;
        return await q.OrderBy(b => b.Name)
            .Select(b => new OptionItem(b.Id, english && b.NameEn != null ? b.NameEn : b.Name))
            .ToListAsync(ct);
    }

    // ===================================================================== branch: draft / submit / cancel

    public async Task<StockResult> SaveAsync(ClaimsPrincipal user, StockRequestInput input, IReadOnlyList<IFormFile> files, CancellationToken ct)
    {
        var userId = UserIdOf(user);
        var submit = input.Intent == "submit";

        StockRequest? request = null;
        if (input.Id is int id)
        {
            request = await _context.StockRequests.Include(r => r.Lines).Include(r => r.Attachments).FirstOrDefaultAsync(r => r.Id == id, ct);
            if (request is null)
                return StockResult.NotFound();
            if (request.BranchId != input.BranchId)
                return StockResult.Forbidden();
        }
        if (!await CoversBranchAsync(user, Policies.CreateStockRequests, input.BranchId)
            || !await _context.Branches.AnyAsync(b => b.Id == input.BranchId && b.IsActive, ct))
            return StockResult.Forbidden();
        if (request is not null && !StockRequestRules.CanApply(request.Status, StockRequestAction.EditDraft))
            return StockResult.NotAllowed(UiText.T("الطلب ده اتبعت خلاص — مينفعش يتعدّل."));

        var errors = new List<string>();
        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.Priority))
            errors.Add(UiText.T("نوع الطلب أو الأولوية مش صحيحة."));
        var today = AppClock.Today;
        if (input.Kind == StockRequestKind.Extra && input.NeededBy is null)
            input.NeededBy = today; // الطلب الإضافي = نفس اليوم
        if (input.NeededBy is DateOnly needed && needed < today)
            errors.Add(UiText.T("تاريخ «مطلوب وصوله قبل» لازم يكون النهارده أو بعده."));
        var notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        if (notes?.Length > 1000)
            errors.Add(UiText.T("الملاحظات أطول من 1000 حرف."));

        var wanted = input.Qty.Where(kv => kv.Value is decimal q && q != 0).ToDictionary(kv => kv.Key, kv => kv.Value!.Value);
        var items = await _context.InventoryItems.AsNoTracking().Where(i => wanted.Keys.Contains(i.Id))
            .Select(i => new { i.Id, i.Name, i.NameEn, i.IsActive }).ToDictionaryAsync(i => i.Id, ct);
        var previousItemIds = request?.Lines.Select(l => l.ItemId).ToHashSet() ?? new HashSet<int>();
        foreach (var (itemId, qty) in wanted)
        {
            if (!items.TryGetValue(itemId, out var item) || (!item.IsActive && !previousItemIds.Contains(itemId)))
                errors.Add(UiText.T("فيه صنف في الطلب مش موجود أو متوقف."));
            else if (!StockRequestRules.IsValidQuantity(qty) || qty == 0)
                errors.Add(UiText.T("كمية «{0}» مش صحيحة (رقم موجب، لحد 3 أرقام عشرية).", UiLanguage.Pick(item.Name, item.NameEn)));
        }
        if (wanted.Count == 0)
            errors.Add(UiText.T("السلة فاضية — زوّد كمية صنف واحد على الأقل."));

        var currentFiles = request?.Attachments.Count(a => a.IsActive) ?? 0;
        if (files.Count > 0)
        {
            if (currentFiles + files.Count > MaxAttachments)
                errors.Add(UiText.T("أقصى عدد {0} ملفات للطلب.", MaxAttachments));
            else if (await _uploads.ValidateAsync(files, RequestFileExtensions, UiText.T("صور أو PDF بس")) is string bad)
                errors.Add(bad);
        }
        if (errors.Count > 0)
            return StockResult.Invalid(errors.Distinct().ToList());

        var stored = files.Count > 0 ? await _uploads.StoreFilesAsync(files, AttachmentFolder, ct) : new List<StoredUpload>();
        var now = DateTime.UtcNow;
        await using var tx = await _context.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
        try
        {
            if (request is null)
            {
                request = new StockRequest
                {
                    // رقم مؤقت لحد ما الـ Id يتعرف — بيتبدل لـ REQ-#### في نفس الـ transaction
                    Number = "TMP-" + Guid.NewGuid().ToString("N")[..12],
                    BranchId = input.BranchId,
                    FromLocationId = await _ledger.MainWarehouseIdAsync(ct),
                    CreatedAt = now,
                    CreatedBy = userId
                };
                _context.StockRequests.Add(request);
            }
            else
            {
                request.UpdatedAt = now;
                request.UpdatedBy = userId;
            }

            request.Kind = input.Kind;
            request.Priority = input.Priority;
            request.NeededBy = input.NeededBy;
            request.Notes = notes;

            foreach (var line in request.Lines.Where(l => !wanted.ContainsKey(l.ItemId)).ToList())
            {
                request.Lines.Remove(line);
                _context.StockRequestLines.Remove(line);
            }
            foreach (var (itemId, qty) in wanted)
            {
                var line = request.Lines.FirstOrDefault(l => l.ItemId == itemId);
                if (line is null)
                    request.Lines.Add(new StockRequestLine { ItemId = itemId, Requested = qty });
                else
                    line.Requested = qty;
            }
            foreach (var f in stored)
                request.Attachments.Add(new StockRequestAttachment
                {
                    Purpose = StockAttachmentPurpose.Request, FilePath = f.Key, FileName = f.FileName, ContentType = f.ContentType,
                    SizeBytes = f.SizeBytes, UploadedByUserId = userId, CreatedAt = now, CreatedBy = userId
                });

            if (submit)
            {
                request.Status = StockRequestRules.Next(request.Status, StockRequestAction.Submit);
                request.SubmittedAt = now;
                request.SubmittedBy = userId;
            }

            await _context.SaveChangesAsync(ct);
            if (request.Number.StartsWith("TMP-", StringComparison.Ordinal))
            {
                request.Number = NumberFor(request.Id);
                await _context.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Stock request save conflict (branch {BranchId})", input.BranchId);
            return StockResult.Conflict();
        }

        if (submit)
        {
            var branch = await BranchNameAsync(request.BranchId, ct);
            var urgent = request.Priority == StockRequestPriority.Urgent ? " (عاجل)" : string.Empty;
            await _notifications.NotifyPermissionHoldersAsync(Policies.FulfillStockRequests,
                $"طلب بضاعة جديد {request.Number} من {branch}{urgent} — {InventoryText.KindAr(request.Kind)}، {request.Lines.Count} صنف.",
                NotificationEntityType.StockRequest, request.Id, excludeUserId: userId, cancellationToken: ct);
        }

        return StockResult.Done(request.Id, submit
            ? UiText.T("تم إرسال الطلب {0} للمخزن الرئيسي.", request.Number)
            : UiText.T("تم حفظ الطلب {0} كمسودة.", request.Number));
    }

    /// <summary>«REQ-0142» (4 digits minimum).</summary>
    public static string NumberFor(int id) => "REQ-" + id.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<StockResult> CancelAsync(ClaimsPrincipal user, int id, CancellationToken ct)
    {
        var request = await _context.StockRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null)
            return StockResult.NotFound();
        if (!await CoversBranchAsync(user, Policies.CreateStockRequests, request.BranchId))
            return StockResult.Forbidden();
        if (!StockRequestRules.CanApply(request.Status, StockRequestAction.Cancel))
            return StockResult.NotAllowed(UiText.T("مينفعش تلغي الطلب بعد ما المخزن اعتمده."));

        request.Status = StockRequestRules.Next(request.Status, StockRequestAction.Cancel);
        request.CancelledAt = DateTime.UtcNow;
        request.CancelledBy = UserIdOf(user);
        return await SaveOrConflictAsync(request, UiText.T("تم إلغاء الطلب {0}.", request.Number), ct);
    }

    // ===================================================================== warehouse: approve / reject / ship

    public async Task<StockResult> ApproveAsync(ClaimsPrincipal user, int id, Dictionary<int, decimal?> approved, CancellationToken ct)
    {
        if (!await HoldsAsync(user, Policies.FulfillStockRequests))
            return StockResult.Forbidden();
        var request = await LoadWithLinesAsync(id, ct);
        if (request is null)
            return StockResult.NotFound();
        if (!StockRequestRules.CanApply(request.Status, StockRequestAction.Approve))
            return StockResult.NotAllowed(UiText.T("الطلب ده مش مستني اعتماد."));

        var available = await StockRequestQueries.BalancesAsync(_context, request.FromLocationId, request.Lines.Select(l => l.ItemId), ct);
        var errors = new List<string>();
        foreach (var line in request.Lines)
        {
            var a = approved.TryGetValue(line.Id, out var v) && v is decimal d ? d : 0m;
            var onHand = available.GetValueOrDefault(line.ItemId);
            if (!StockRequestRules.IsValidApproved(line.Requested, a, onHand))
                errors.Add(UiText.T("«{0}»: المعتمد لازم يكون بين 0 و{1} (المطلوب {2}، المتاح {3}).", InventoryText.ItemName(line.Item),
                    InventoryText.Qty(Math.Min(line.Requested, Math.Max(onHand, 0))), InventoryText.Qty(line.Requested), InventoryText.Qty(onHand)));
            line.Approved = a;
            line.Sent = a; // «المشحون» = المعتمد افتراضيًا، ويتعدّل قبل الشحن
        }
        if (errors.Count == 0 && request.Lines.All(l => l.Approved == 0))
            errors.Add(UiText.T("اعتمد كمية لصنف واحد على الأقل — أو ارفض الطلب."));
        if (errors.Count > 0)
            return StockResult.Invalid(errors);

        request.Status = StockRequestRules.Next(request.Status, StockRequestAction.Approve);
        request.ApprovedAt = DateTime.UtcNow;
        request.ApprovedBy = UserIdOf(user);
        return await SaveOrConflictAsync(request, UiText.T("تم اعتماد الطلب {0} — قيد التجهيز.", request.Number), ct);
    }

    public async Task<StockResult> RejectAsync(ClaimsPrincipal user, int id, string? reason, CancellationToken ct)
    {
        if (!await HoldsAsync(user, Policies.FulfillStockRequests))
            return StockResult.Forbidden();
        var request = await _context.StockRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null)
            return StockResult.NotFound();
        if (!StockRequestRules.CanApply(request.Status, StockRequestAction.Reject))
            return StockResult.NotAllowed(UiText.T("مينفعش ترفض الطلب ده في حالته الحالية."));
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason))
            return StockResult.Invalid(new() { UiText.T("سبب الرفض مطلوب.") });
        if (reason.Length > 500)
            return StockResult.Invalid(new() { UiText.T("سبب الرفض أطول من 500 حرف.") });

        request.Status = StockRequestRules.Next(request.Status, StockRequestAction.Reject);
        request.RejectedAt = DateTime.UtcNow;
        request.RejectedBy = UserIdOf(user);
        request.RejectReason = reason;
        var result = await SaveOrConflictAsync(request, UiText.T("تم رفض الطلب {0}.", request.Number), ct);
        if (result.Ok)
            await NotifyBranchAsync(request, Policies.CreateStockRequests, $"المخزن رفض طلب البضاعة {request.Number}: {reason}", UserIdOf(user), ct);
        return result;
    }

    public async Task<StockResult> ShipAsync(ClaimsPrincipal user, int id, Dictionary<int, decimal?> sent, CancellationToken ct)
    {
        if (!await HoldsAsync(user, Policies.FulfillStockRequests))
            return StockResult.Forbidden();
        var userId = UserIdOf(user);

        await using var tx = await _ledger.BeginAsync(ct);
        var request = await LoadWithLinesAsync(id, ct);
        if (request is null)
            return StockResult.NotFound();
        if (!StockRequestRules.CanApply(request.Status, StockRequestAction.Ship))
            return StockResult.NotAllowed(UiText.T("الطلب ده مش جاهز للشحن (لازم يتعتمد الأول، ومايكونش اتشحن قبل كده)."));

        var errors = new List<string>();
        foreach (var line in request.Lines)
        {
            var approved = line.Approved ?? 0m;
            var s = sent.TryGetValue(line.Id, out var v) && v is decimal d ? d : approved;
            if (!StockRequestRules.IsValidSent(approved, s))
                errors.Add(UiText.T("«{0}»: المشحون لازم يكون بين 0 و{1} (المعتمد).", InventoryText.ItemName(line.Item), InventoryText.Qty(approved)));
            line.Sent = s;
        }
        if (errors.Count == 0 && request.Lines.All(l => l.Sent == 0))
            errors.Add(UiText.T("مفيش أي كمية هتتشحن — لو مش هتشحن حاجة ارفض الطلب."));
        if (errors.Count > 0)
            return StockResult.Invalid(errors);

        try
        {
            await _ledger.PostAsync(request.Lines.Where(l => l.Sent > 0)
                .Select(l => new StockPosting(l.ItemId, request.FromLocationId, -l.Sent!.Value, StockMovementType.RequestShipment,
                    Reference: request.Number, StockRequestId: request.Id)).ToList(), userId, ct);
        }
        catch (InsufficientStockException ex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            var item = request.Lines.First(l => l.ItemId == ex.ItemId).Item;
            return StockResult.Invalid(new()
            {
                UiText.T("رصيد «{0}» في المخزن مش كفاية: المتاح {1} والمطلوب شحنه {2}. قلّل الكمية أو استلم من المورد الأول.",
                    InventoryText.ItemName(item), InventoryText.Qty(ex.Available), InventoryText.Qty(ex.Wanted))
            });
        }

        request.Status = StockRequestRules.Next(request.Status, StockRequestAction.Ship);
        request.ShippedAt = DateTime.UtcNow;
        request.ShippedBy = userId;
        var result = await CommitOrConflictAsync(tx, UiText.T("تم شحن الطلب {0} وخصم الكميات من المخزن.", request.Number), request.Id, ct);
        if (result.Ok)
            await NotifyBranchAsync(request, Policies.ConfirmStockReceipt,
                $"طلب البضاعة {request.Number} اتشحن من المخزن الرئيسي — أكّد الاستلام أول ما يوصل.", userId, ct);
        return result;
    }

    // ===================================================================== branch: receipt

    public async Task<StockResult> ReceiveAsync(ClaimsPrincipal user, int id, ReceiveInput input, IReadOnlyList<IFormFile> photos, CancellationToken ct)
    {
        var userId = UserIdOf(user);
        var peek = await _context.StockRequests.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.BranchId }).FirstOrDefaultAsync(ct);
        if (peek is null)
            return StockResult.NotFound();
        if (!await CoversBranchAsync(user, Policies.ConfirmStockReceipt, peek.BranchId))
            return StockResult.Forbidden(); // فرع تاني

        var request = await LoadWithLinesAsync(id, ct, withAttachments: true);
        if (request is null)
            return StockResult.NotFound();
        if (!StockRequestRules.CanApply(request.Status, StockRequestAction.Receive))
            return StockResult.NotAllowed(UiText.T("الطلب ده اتأكد استلامه قبل كده أو لسه ماتشحنش."));

        var errors = new List<string>();
        var anyDifference = false;
        foreach (var line in request.Lines)
        {
            var sentQty = line.Sent ?? 0m;
            var r = input.Received.TryGetValue(line.Id, out var v) && v is decimal d ? d : sentQty;
            var damaged = input.Damaged.TryGetValue(line.Id, out var dm) && dm;
            var note = input.Note.TryGetValue(line.Id, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : null;
            if (!StockRequestRules.IsValidReceived(sentQty, r))
                errors.Add(UiText.T("«{0}»: المستلم لازم يكون بين 0 و{1} (المشحون).", InventoryText.ItemName(line.Item), InventoryText.Qty(sentQty)));
            if (note?.Length > 500)
                errors.Add(UiText.T("ملاحظة «{0}» أطول من 500 حرف.", InventoryText.ItemName(line.Item)));
            line.Received = r;
            line.IsDamaged = damaged;
            line.Note = note;
            anyDifference |= StockRequestRules.HasDifference(sentQty, r, damaged);
        }
        var receiptNote = string.IsNullOrWhiteSpace(input.ReceiptNote) ? null : input.ReceiptNote.Trim();
        if (receiptNote?.Length > 1000)
            errors.Add(UiText.T("الملاحظات أطول من 1000 حرف."));

        var existingPhotos = request.Attachments.Count(a => a.IsActive && a.Purpose == StockAttachmentPurpose.Receipt);
        if (photos.Count > 0)
        {
            if (request.Attachments.Count(a => a.IsActive) + photos.Count > MaxAttachments)
                errors.Add(UiText.T("أقصى عدد {0} ملفات للطلب.", MaxAttachments));
            else if (await _uploads.ValidateAsync(photos, PhotoExtensions, UiText.T("صور بس")) is string bad)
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
            var branchLocationId = await _ledger.BranchLocationIdAsync(request.BranchId, ct);
            await _ledger.PostAsync(request.Lines.Where(l => l.Received > 0)
                .Select(l => new StockPosting(l.ItemId, branchLocationId, l.Received!.Value, StockMovementType.RequestReceipt,
                    Note: l.Note, Reference: request.Number, StockRequestId: request.Id)).ToList(), userId, ct);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Branch stock location create conflict (branch {BranchId})", request.BranchId);
            return StockResult.Conflict();
        }

        foreach (var f in stored)
            request.Attachments.Add(new StockRequestAttachment
            {
                Purpose = StockAttachmentPurpose.Receipt, FilePath = f.Key, FileName = f.FileName, ContentType = f.ContentType,
                SizeBytes = f.SizeBytes, UploadedByUserId = userId, CreatedAt = now, CreatedBy = userId
            });
        request.Status = StockRequestRules.Next(request.Status, StockRequestAction.Receive, anyDifference);
        request.ReceivedAt = now;
        request.ReceivedBy = userId;
        request.ReceiptNote = receiptNote;

        var result = await CommitOrConflictAsync(tx, anyDifference
            ? UiText.T("تم تأكيد استلام {0} بفروقات — المخزن وصله إشعار.", request.Number)
            : UiText.T("تم تأكيد استلام {0} وإضافة الكميات لرصيد الفرع.", request.Number), request.Id, ct);
        if (result.Ok && anyDifference)
        {
            var branch = await BranchNameAsync(request.BranchId, ct);
            await _notifications.NotifyPermissionHoldersAsync(Policies.FulfillStockRequests,
                $"طلب البضاعة {request.Number} ({branch}) اتستلم بفروقات — {request.Lines.Count(l => StockRequestRules.HasDifference(l.Sent ?? 0, l.Received ?? 0, l.IsDamaged))} صنف فيه فرق أو تالف.",
                NotificationEntityType.StockRequest, request.Id, excludeUserId: userId, cancellationToken: ct);
        }
        return result;
    }

    // ===================================================================== helpers

    private Task<StockRequest?> LoadWithLinesAsync(int id, CancellationToken ct, bool withAttachments = false)
    {
        IQueryable<StockRequest> q = _context.StockRequests.Include(r => r.Lines).ThenInclude(l => l.Item);
        if (withAttachments)
            q = q.Include(r => r.Attachments);
        return q.FirstOrDefaultAsync(r => r.Id == id, ct);
    }

    private async Task<StockResult> SaveOrConflictAsync(StockRequest request, string message, CancellationToken ct)
    {
        try
        {
            await _context.SaveChangesAsync(ct);
            return StockResult.Done(request.Id, message);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Stock request {Id} changed concurrently", request.Id);
            return StockResult.Conflict();
        }
    }

    private async Task<StockResult> CommitOrConflictAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, string message, int id, CancellationToken ct)
    {
        try
        {
            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return StockResult.Done(id, message);
        }
        catch (Exception ex) when (ex is DbUpdateException || IsDeadlock(ex))
        {
            _logger.LogWarning(ex, "Stock request {Id}: concurrent change, rolled back", id);
            return StockResult.Conflict();
        }
    }

    private static bool IsDeadlock(Exception ex) =>
        ex is Microsoft.Data.SqlClient.SqlException { Number: 1205 } || ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 1205 };

    private async Task<string> BranchNameAsync(int branchId, CancellationToken ct) =>
        await _context.Branches.AsNoTracking().Where(b => b.Id == branchId).Select(b => b.Name).FirstOrDefaultAsync(ct) ?? string.Empty;

    private async Task NotifyBranchAsync(StockRequest request, string key, string message, string excludeUserId, CancellationToken ct)
    {
        try
        {
            var actors = await _hierarchy.BranchActorsAsync(request.BranchId, key);
            var items = actors.Where(u => u.Id != excludeUserId).Select(u => (u.Id, message, request.Id)).ToList();
            await _notifications.NotifyManyAsync(items, NotificationEntityType.StockRequest, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not notify branch {BranchId} about stock request {Id}", request.BranchId, request.Id);
        }
    }
}
