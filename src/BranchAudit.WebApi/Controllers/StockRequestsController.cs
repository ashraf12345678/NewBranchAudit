using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-22: Inventory — the branch side of a goods order:
///   «طلب بضاعة» (Create / Edit = the basket, mockup 1; CreateStockRequests on the branch), «طلبات البضاعة» (Index: the
///   orders the user's keys cover), «تفاصيل الطلب» (Details), «استلام الطلب» (Receive, mockup 6; ConfirmStockReceipt on the
///   branch), the order files (Attachment) and Open (where a notification lands).
/// Every change goes through IStockRequestService (state machine + per-key branch scope); this controller only maps the
/// result: 403 → Forbid, 404 → NotFound, 400/409 with errors → the same page again with ErrorMessages.
/// </summary>
[Authorize]
public class StockRequestsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IStockRequestService _service;
    private readonly IStockRequestViewBuilder _views;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IFileStorageService _storage;
    private readonly InventoryOptions _options;

    public StockRequestsController(IApplicationDbContext context, IStockRequestService service, IStockRequestViewBuilder views,
        IAuthorizationService authorization, IOrgScopeService scope, IFileStorageService storage, IOptions<InventoryOptions> options)
    {
        _context = context;
        _service = service;
        _views = views;
        _authorization = authorization;
        _scope = scope;
        _storage = storage;
        _options = options.Value;
    }

    private async Task<bool> HoldsAsync(string key) => (await _authorization.AuthorizeAsync(User, key)).Succeeded;

    // ===================================================================== list

    public static readonly string[] Tabs = { "open", "shipped", "done", "draft", "all" };

    [HttpGet]
    public async Task<IActionResult> Index(string? tab, int? branchId, CancellationToken ct)
    {
        var spec = await StockRequestQueries.ListScopeAsync(User, _authorization, _scope);
        if (spec is null)
            return Forbid();
        if (branchId is int bid && !spec.AllowsBranch(bid))
            return Forbid();

        // drafts are the branch's own business: only where the user may create orders
        var createSpec = await HoldsAsync(Policies.CreateStockRequests) ? await _scope.ScopeAsync(User, Policies.CreateStockRequests) : null;
        var confirmSpec = await HoldsAsync(Policies.ConfirmStockReceipt) ? await _scope.ScopeAsync(User, Policies.ConfirmStockReceipt) : null;
        var draftAll = createSpec?.IsAll == true;
        var draftBranches = createSpec?.BranchIds ?? new HashSet<int>();

        var q = StockRequestQueries.InScope(_context.StockRequests.AsNoTracking(), spec)
            .Where(r => r.Status != StockRequestStatus.Draft || draftAll || draftBranches.Contains(r.BranchId));
        if (branchId is int b) q = q.Where(r => r.BranchId == b);

        var vm = new StockRequestListViewModel
        {
            Tab = Tabs.Contains(tab) ? tab! : "open",
            BranchId = branchId,
            CanCreate = createSpec is not null,
            TabCounts = new Dictionary<string, int>
            {
                ["open"] = await q.CountAsync(r => r.Status == StockRequestStatus.Submitted || r.Status == StockRequestStatus.Approved, ct),
                ["shipped"] = await q.CountAsync(r => r.Status == StockRequestStatus.Shipped, ct),
                ["draft"] = await q.CountAsync(r => r.Status == StockRequestStatus.Draft, ct)
            }
        };
        q = vm.Tab switch
        {
            "open" => q.Where(r => r.Status == StockRequestStatus.Submitted || r.Status == StockRequestStatus.Approved),
            "shipped" => q.Where(r => r.Status == StockRequestStatus.Shipped),
            "done" => q.Where(r => r.Status == StockRequestStatus.Received || r.Status == StockRequestStatus.ReceivedWithDifferences
                || r.Status == StockRequestStatus.Rejected || r.Status == StockRequestStatus.Cancelled),
            "draft" => q.Where(r => r.Status == StockRequestStatus.Draft),
            _ => q
        };
        var english = UiLanguage.IsEnglish;
        var rows = await q.OrderByDescending(r => r.Id).Take(300)
            .Select(r => new
            {
                r.Id, r.Number, r.BranchId, Branch = english && r.Branch.NameEn != null ? r.Branch.NameEn : r.Branch.Name, r.Kind, r.Priority,
                r.Status, Lines = r.Lines.Count, r.NeededBy, r.SubmittedAt, r.CreatedAt
            }).ToListAsync(ct);
        vm.Rows = rows.Select(r => new StockRequestRow
        {
            Id = r.Id, Number = r.Number, BranchName = r.Branch, Kind = r.Kind, Priority = r.Priority, Status = r.Status, Lines = r.Lines,
            NeededBy = r.NeededBy, SubmittedAt = r.SubmittedAt, CreatedAt = r.CreatedAt,
            AfterExtraCutoff = r.Kind == StockRequestKind.Extra && r.SubmittedAt is DateTime at && _options.IsAfterExtraCutoff(AppClock.ToBusinessTime(at)),
            CanEdit = r.Status == StockRequestStatus.Draft && createSpec is not null && createSpec.AllowsBranch(r.BranchId),
            CanReceive = r.Status == StockRequestStatus.Shipped && confirmSpec is not null && confirmSpec.AllowsBranch(r.BranchId)
        }).ToList();

        var branchIds = await StockRequestQueries.InScope(_context.StockRequests.AsNoTracking(), spec).Select(r => r.BranchId).Distinct().ToListAsync(ct);
        vm.Branches = await _context.Branches.AsNoTracking().Where(x => branchIds.Contains(x.Id)).OrderBy(x => x.Name)
            .Select(x => new OptionItem(x.Id, english && x.NameEn != null ? x.NameEn : x.Name)).ToListAsync(ct);
        return View(vm);
    }

    // ===================================================================== basket («طلب بضاعة»)

    [Authorize(Policy = Policies.CreateStockRequests)]
    [HttpGet]
    public async Task<IActionResult> Create(int? branchId, StockRequestKind? kind, CancellationToken ct)
    {
        var branches = await _service.BranchesForAsync(User, Policies.CreateStockRequests, ct);
        if (branches.Count == 0)
            return View("Edit", new StockRequestEditViewModel { HasBranch = false });
        if (branchId is int bid && branches.All(b => b.Id != bid))
            return Forbid();
        var input = new StockRequestInput { BranchId = branchId ?? branches[0].Id, Kind = kind is StockRequestKind k && Enum.IsDefined(k) ? k : StockRequestKind.Regular };
        if (input.Kind == StockRequestKind.Extra)
            input.NeededBy = AppClock.Today;
        return View("Edit", await BuildEditAsync(input, null, branches, new List<string>(), ct));
    }

    [Authorize(Policy = Policies.CreateStockRequests)]
    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var request = await _views.LoadAsync(id, ct);
        if (request is null)
            return NotFound();
        var access = await _service.AccessAsync(User, request);
        if (!access.CanEdit)
            return access.CanView ? RedirectToAction(nameof(Details), new { id }) : Forbid();
        var input = new StockRequestInput
        {
            Id = request.Id, BranchId = request.BranchId, Kind = request.Kind, Priority = request.Priority, NeededBy = request.NeededBy,
            Notes = request.Notes, Qty = request.Lines.ToDictionary(l => l.ItemId, l => (decimal?)l.Requested)
        };
        return View(await BuildEditAsync(input, request, await _service.BranchesForAsync(User, Policies.CreateStockRequests, ct), new List<string>(), ct));
    }

    [Authorize(Policy = Policies.CreateStockRequests)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(StockRequestService.MaxAttachments * TaskAttachmentService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Save(StockRequestInput input, List<IFormFile>? files, CancellationToken ct)
    {
        var result = await _service.SaveAsync(User, input, files ?? new List<IFormFile>(), ct);
        if (result.Status == 403) return Forbid();
        if (result.Status == 404) return NotFound();
        if (!result.Ok)
        {
            var existing = input.Id is int id ? await _views.LoadAsync(id, ct) : null;
            var errors = result.Errors.ToList();
            if (files is { Count: > 0 }) errors.Add(UiText.T("الملفات اللي اخترتها ماتحفظتش — اختارها تاني."));
            Response.StatusCode = result.Status == 409 ? 409 : 400;
            return View("Edit", await BuildEditAsync(input, existing, await _service.BranchesForAsync(User, Policies.CreateStockRequests, ct), errors, ct));
        }
        TempData["ToastSuccess"] = result.Message;
        return input.Intent == "submit"
            ? RedirectToAction(nameof(Details), new { id = result.Id })
            : RedirectToAction(nameof(Edit), new { id = result.Id });
    }

    [Authorize(Policy = Policies.CreateStockRequests)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, CancellationToken ct)
    {
        var result = await _service.CancelAsync(User, id, ct);
        if (result.Status == 403) return Forbid();
        if (result.Status == 404) return NotFound();
        if (!result.Ok)
            return await DetailsWithErrorsAsync(id, result, ct);
        TempData["ToastSuccess"] = result.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>A refused action (400 / 409): the details page again, with the reason and that status code.</summary>
    private async Task<IActionResult> DetailsWithErrorsAsync(int id, StockResult result, CancellationToken ct)
    {
        var request = await _views.LoadAsync(id, ct);
        if (request is null)
            return NotFound();
        var vm = await _views.BuildAsync(request, await _service.AccessAsync(User, request), Url, ct);
        vm.ErrorMessages = result.Errors.ToList();
        Response.StatusCode = result.Status;
        return View(nameof(Details), vm);
    }

    private async Task<StockRequestEditViewModel> BuildEditAsync(StockRequestInput input, StockRequest? existing, List<OptionItem> branches,
        List<string> errors, CancellationToken ct)
    {
        var inRequest = existing?.Lines.Select(l => l.ItemId).ToHashSet() ?? new HashSet<int>();
        var sections = await _context.ItemSections.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var items = await _context.InventoryItems.AsNoTracking()
            .Where(i => (i.IsActive && i.Section.IsActive) || inRequest.Contains(i.Id))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);
        var allSections = sections.Concat(await _context.ItemSections.AsNoTracking()
            .Where(s => !s.IsActive && items.Select(i => i.SectionId).Contains(s.Id)).ToListAsync(ct)).ToList();
        var now = AppClock.Now;
        // 2026-11-28 (phase 2): the branch's balance + its minimum per item (BranchInventoryQueries)
        var balances = await BranchInventoryQueries.BranchBalancesAsync(_context, input.BranchId, ct);
        var minimums = await BranchInventoryQueries.MinimumsAsync(_context, input.BranchId, ct);

        return new StockRequestEditViewModel
        {
            Id = existing?.Id,
            Number = existing?.Number,
            BranchId = input.BranchId,
            BranchName = branches.FirstOrDefault(b => b.Id == input.BranchId)?.Label ?? string.Empty,
            Branches = branches,
            Input = input,
            ItemCount = items.Count,
            ErrorMessages = errors,
            ExtraCutoff = _options.Cutoff.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            AfterExtraCutoff = _options.IsAfterExtraCutoff(now),
            BusinessNow = now,
            Attachments = existing?.Attachments.Where(a => a.IsActive).Select(a => new AttachmentView(a.Id, a.FileName,
                Url.Action(nameof(Attachment), new { id = a.Id }) ?? "", a.IsImage, a.Purpose, InventoryText.When(a.CreatedAt))).ToList() ?? new(),
            Sections = allSections.Select(s => new BasketSection
            {
                SectionId = s.Id,
                Name = InventoryText.SectionName(s),
                Items = items.Where(i => i.SectionId == s.Id).Select(i => new BasketItem
                {
                    ItemId = i.Id, Name = InventoryText.ItemName(i), ErpCode = i.ErpCode, UomText = i.UomText,
                    BranchBalance = balances.GetValueOrDefault(i.Id),
                    BranchMin = minimums.TryGetValue(i.Id, out var mn) ? mn : null
                }).ToList()
            }).Where(s => s.Items.Count > 0).ToList()
        };
    }

    // ===================================================================== details / receipt

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var request = await _views.LoadAsync(id, ct);
        if (request is null)
            return NotFound();
        var access = await _service.AccessAsync(User, request);
        if (!access.CanView)
            return Forbid();
        return View(await _views.BuildAsync(request, access, Url, ct));
    }

    [Authorize(Policy = Policies.ConfirmStockReceipt)]
    [HttpGet]
    public async Task<IActionResult> Receive(int id, CancellationToken ct)
    {
        var request = await _views.LoadAsync(id, ct);
        if (request is null)
            return NotFound();
        var access = await _service.AccessAsync(User, request);
        if (!access.CanReceive)
        {
            if (!access.CanView)
                return Forbid();
            TempData["ToastError"] = UiText.T("الطلب ده مش مستني تأكيد استلام.");
            return RedirectToAction(nameof(Details), new { id });
        }
        return View(await _views.BuildAsync(request, access, Url, ct));
    }

    [Authorize(Policy = Policies.ConfirmStockReceipt)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(StockRequestService.MaxAttachments * TaskAttachmentService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Receive(int id, ReceiveInput input, List<IFormFile>? photos, CancellationToken ct)
    {
        var result = await _service.ReceiveAsync(User, id, input, photos ?? new List<IFormFile>(), ct);
        if (result.Status == 403) return Forbid();
        if (result.Status == 404) return NotFound();
        if (!result.Ok)
        {
            var request = await _views.LoadAsync(id, ct);
            if (request is null) return NotFound();
            var vm = await _views.BuildAsync(request, await _service.AccessAsync(User, request), Url, ct);
            // keep what was typed
            foreach (var line in vm.Lines)
            {
                if (input.Received.TryGetValue(line.LineId, out var r)) line.Received = r;
                if (input.Note.TryGetValue(line.LineId, out var n)) line.Note = n;
                line.IsDamaged = input.Damaged.TryGetValue(line.LineId, out var d) && d;
            }
            vm.ReceiptNote = input.ReceiptNote;
            vm.ErrorMessages = result.Errors.ToList();
            if (photos is { Count: > 0 }) vm.ErrorMessages.Add(UiText.T("الصور اللي اخترتها ماتحفظتش — اختارها تاني."));
            Response.StatusCode = result.Status;
            return vm.Access.CanReceive ? View(vm) : View(nameof(Details), vm);
        }
        TempData["ToastSuccess"] = result.Message;
        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>Serves an order file to anyone who may view the order.</summary>
    [HttpGet]
    public async Task<IActionResult> Attachment(int id, CancellationToken ct)
    {
        var file = await _context.StockRequestAttachments.AsNoTracking().Include(a => a.StockRequest)
            .FirstOrDefaultAsync(a => a.Id == id && a.IsActive, ct);
        if (file is null || !(await _service.AccessAsync(User, file.StockRequest)).CanView)
            return NotFound();
        var path = _storage.GetPrivateFilePath(file.FilePath);
        if (path is null)
            return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return file.IsImage ? PhysicalFile(path, file.ContentType) : PhysicalFile(path, file.ContentType, file.FileName);
    }

    /// <summary>A notification lands here: the receipt page for the branch that must confirm, the inbox panel for the
    /// warehouse, the basket for a draft, else the details.</summary>
    [HttpGet]
    public async Task<IActionResult> Open(int id, CancellationToken ct)
    {
        var request = await _context.StockRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null)
            return NotFound();
        var access = await _service.AccessAsync(User, request);
        if (access.CanReceive) return RedirectToAction(nameof(Receive), new { id });
        if (access.IsWarehouse && request.Status != StockRequestStatus.Draft)
            return RedirectToAction("Index", "StockInbox", new { tab = StockInboxController.TabOf(request.Status), id });
        if (access.CanEdit) return RedirectToAction(nameof(Edit), new { id });
        if (access.CanView) return RedirectToAction(nameof(Details), new { id });
        var (action, controller) = await LandingPage.ForAsync(User, _authorization);
        return RedirectToAction(action, controller);
    }
}
