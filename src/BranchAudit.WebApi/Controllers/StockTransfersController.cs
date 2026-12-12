using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: Inventory phase 2 — «تحويلات واردة» (Index: incoming / done / sent), the transfer page (Details, with the
/// receipt form for ConfirmStockTransfer on the receiving branch), Receive (POST, photos), Attachment and Open (where a
/// notification lands). Seeing a transfer = ConfirmStockTransfer on the receiving branch, or ViewBranchInventory /
/// EnterBranchInventory on the sending or receiving branch. Every change goes through IStockTransferService.
/// </summary>
[Authorize]
public class StockTransfersController : Controller
{
    public static readonly string[] Tabs = { "incoming", "done", "sent" };

    private readonly IApplicationDbContext _context;
    private readonly IStockTransferService _service;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IFileStorageService _storage;
    private readonly UserManager<ApplicationUser> _users;

    public StockTransfersController(IApplicationDbContext context, IStockTransferService service, IAuthorizationService authorization,
        IOrgScopeService scope, IFileStorageService storage, UserManager<ApplicationUser> users)
    {
        _context = context;
        _service = service;
        _authorization = authorization;
        _scope = scope;
        _storage = storage;
        _users = users;
    }

    private async Task<ScopeSpec?> SpecAsync(string key) =>
        (await _authorization.AuthorizeAsync(User, key)).Succeeded ? await _scope.ScopeAsync(User, key) : null;

    private sealed record Access(ScopeSpec? Confirm, ScopeSpec? View, ScopeSpec? Enter)
    {
        public bool CanReceive(StockTransfer t) => Confirm?.AllowsBranch(t.ToBranchId) == true;
        public bool CanView(StockTransfer t) => CanReceive(t)
            || View?.AllowsBranch(t.FromBranchId) == true || View?.AllowsBranch(t.ToBranchId) == true
            || Enter?.AllowsBranch(t.FromBranchId) == true;
        public bool Any => Confirm is not null || View is not null || Enter is not null;
    }

    private async Task<Access> AccessAsync() => new(await SpecAsync(Policies.ConfirmStockTransfer),
        await SpecAsync(Policies.ViewBranchInventory), await SpecAsync(Policies.EnterBranchInventory));

    [HttpGet]
    public async Task<IActionResult> Index(string? tab, CancellationToken ct)
    {
        var access = await AccessAsync();
        if (!access.Any)
            return Forbid();
        var all = await _context.StockTransfers.AsNoTracking().Include(t => t.FromBranch).Include(t => t.ToBranch).Include(t => t.Lines)
            .OrderByDescending(t => t.Id).Take(500).ToListAsync(ct);
        var visible = all.Where(access.CanView).ToList();
        bool Incoming(StockTransfer t) => t.Status == StockTransferStatus.Sent && access.CanReceive(t);
        bool Done(StockTransfer t) => StockTransferRulesView.IsDone(t.Status) && (access.CanReceive(t) || access.View?.AllowsBranch(t.ToBranchId) == true);
        bool Sent(StockTransfer t) => access.Enter?.AllowsBranch(t.FromBranchId) == true || access.View?.AllowsBranch(t.FromBranchId) == true;

        var vm = new StockTransferListViewModel
        {
            Tab = Tabs.Contains(tab) ? tab! : "incoming",
            TabCounts = new Dictionary<string, int> { ["incoming"] = visible.Count(Incoming) }
        };
        var rows = vm.Tab switch
        {
            "done" => visible.Where(Done),
            "sent" => visible.Where(Sent),
            _ => visible.Where(Incoming)
        };
        vm.Rows = rows.Select(t => new StockTransferRow
        {
            Id = t.Id, Number = t.Number, FromBranch = UiLanguage.Pick(t.FromBranch.Name, t.FromBranch.NameEn),
            ToBranch = UiLanguage.Pick(t.ToBranch.Name, t.ToBranch.NameEn), BusinessDate = t.BusinessDate, Status = t.Status,
            Lines = t.Lines.Count, TotalSent = t.Lines.Sum(l => l.Sent), SentAt = t.SentAt, CanReceive = Incoming(t)
        }).ToList();
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var vm = await BuildAsync(id, ct);
        return vm is null ? NotFound() : View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Receive(int id, StockTransferReceiveInput input, List<IFormFile>? photos, CancellationToken ct)
    {
        var result = await _service.ReceiveAsync(User, id, input, photos ?? new List<IFormFile>(), ct);
        if (result.Status == 403) return Forbid();
        if (result.Status == 404) return NotFound();
        if (result.Ok)
        {
            TempData["ToastSuccess"] = result.Message;
            return RedirectToAction(nameof(Index), new { tab = "done" });
        }
        var vm = await BuildAsync(id, ct);
        if (vm is null) return NotFound();
        vm.ErrorMessages = result.Errors;
        // keep what was typed
        foreach (var line in vm.Lines)
        {
            if (input.Received.TryGetValue(line.LineId, out var r)) line.Received = r;
            line.IsDamaged = input.Damaged.TryGetValue(line.LineId, out var d) && d;
            if (input.Note.TryGetValue(line.LineId, out var n)) line.Note = n;
        }
        vm.ReceiptNote = input.ReceiptNote;
        return View("Details", vm);
    }

    [HttpGet]
    public async Task<IActionResult> Attachment(int id, CancellationToken ct)
    {
        var file = await _context.StockTransferAttachments.AsNoTracking().Include(a => a.Transfer)
            .FirstOrDefaultAsync(a => a.Id == id && a.IsActive, ct);
        if (file is null || !(await AccessAsync()).CanView(file.Transfer))
            return NotFound();
        var path = _storage.GetPrivateFilePath(file.FilePath);
        if (path is null)
            return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return file.IsImage ? PhysicalFile(path, file.ContentType) : PhysicalFile(path, file.ContentType, file.FileName);
    }

    /// <summary>Notification landing: the transfer page when the reader may see it, else the user's landing page.</summary>
    [HttpGet]
    public async Task<IActionResult> Open(int id, CancellationToken ct)
    {
        var t = await _context.StockTransfers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is not null && (await AccessAsync()).CanView(t))
            return RedirectToAction(nameof(Details), new { id });
        TempData["ToastError"] = UiText.T("التحويل ده مش متاح لحسابك.");
        return RedirectToAction("Start", "Home");
    }

    private async Task<StockTransferDetailsViewModel?> BuildAsync(int id, CancellationToken ct)
    {
        var t = await _context.StockTransfers.AsNoTracking().Include(x => x.FromBranch).Include(x => x.ToBranch)
            .Include(x => x.Lines).ThenInclude(l => l.Item).Include(x => x.Attachments).AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null)
            return null;
        var access = await AccessAsync();
        if (!access.CanView(t))
            return null;
        var ids = new[] { t.SentBy, t.ReceivedBy }.Where(x => x != null).ToList();
        var names = await _users.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName, u.Email })
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email ?? "" : u.FullName, ct);
        return new StockTransferDetailsViewModel
        {
            Id = t.Id, Number = t.Number, FromBranchId = t.FromBranchId,
            FromBranch = UiLanguage.Pick(t.FromBranch.Name, t.FromBranch.NameEn), ToBranch = UiLanguage.Pick(t.ToBranch.Name, t.ToBranch.NameEn),
            BusinessDate = t.BusinessDate, Status = t.Status,
            SentBy = t.SentBy is string s ? names.GetValueOrDefault(s) : null, SentAt = t.SentAt,
            ReceivedBy = t.ReceivedBy is string r ? names.GetValueOrDefault(r) : null, ReceivedAt = t.ReceivedAt, ReceiptNote = t.ReceiptNote,
            CanReceive = t.Status == StockTransferStatus.Sent && access.CanReceive(t),
            Lines = t.Lines.OrderBy(l => l.Item.SortOrder).ThenBy(l => l.Id).Select(l => new StockTransferLineView
            {
                LineId = l.Id, Name = InventoryText.ItemName(l.Item), ErpCode = l.Item.ErpCode, UomText = l.Item.UomText,
                Sent = l.Sent, Received = l.Received, Note = l.Note, IsDamaged = l.IsDamaged
            }).ToList(),
            Attachments = t.Attachments.Where(a => a.IsActive).Select(a => new AttachmentView(a.Id, a.FileName,
                Url.Action(nameof(Attachment), new { id = a.Id }) ?? "", a.IsImage, StockAttachmentPurpose.Receipt, InventoryText.When(a.CreatedAt))).ToList()
        };
    }
}

/// <summary>List helpers for the transfer pages (the state machine itself is Application/Inventory/StockTransferRules).</summary>
public static class StockTransferRulesView
{
    public static bool IsDone(StockTransferStatus s) => Application.Inventory.StockTransferRules.IsConfirmed(s) || s == StockTransferStatus.Cancelled;
}
