using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Domain.Common;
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
/// 2026-11-22: Inventory — «طلبات الفروع» (mockup 2), the warehouse manager's landing page (FulfillStockRequests): KPI row,
/// status tabs, the orders table and a side panel per order (requested / available / approved; then «المشحون» editable
/// before shipping). Actions: Approve («اعتماد وتجهيز», partial allowed), Reject (reason required), Ship («تم الشحن» —
/// deducts the warehouse through the ledger; more than on hand fails). All through IStockRequestService.
/// Not built (out of scope): «تحويل مخزني مباشر», «طباعة قائمة التجهيز».
/// </summary>
[Authorize(Policy = Policies.FulfillStockRequests)]
public class StockInboxController : Controller
{
    public static readonly string[] Tabs = { "new", "preparing", "shipped", "received", "rejected" };

    private readonly IApplicationDbContext _context;
    private readonly IStockRequestService _service;
    private readonly IStockRequestViewBuilder _views;
    private readonly IStockLedgerService _ledger;
    private readonly InventoryOptions _options;

    public StockInboxController(IApplicationDbContext context, IStockRequestService service, IStockRequestViewBuilder views,
        IStockLedgerService ledger, IOptions<InventoryOptions> options)
    {
        _context = context;
        _service = service;
        _views = views;
        _ledger = ledger;
        _options = options.Value;
    }

    /// <summary>The inbox tab an order status lives in.</summary>
    public static string TabOf(StockRequestStatus s) => s switch
    {
        StockRequestStatus.Approved => "preparing",
        StockRequestStatus.Shipped => "shipped",
        StockRequestStatus.Received or StockRequestStatus.ReceivedWithDifferences => "received",
        StockRequestStatus.Rejected or StockRequestStatus.Cancelled => "rejected",
        _ => "new"
    };

    private static StockRequestStatus[] StatusesOf(string tab) => tab switch
    {
        "preparing" => new[] { StockRequestStatus.Approved },
        "shipped" => new[] { StockRequestStatus.Shipped },
        "received" => new[] { StockRequestStatus.Received, StockRequestStatus.ReceivedWithDifferences },
        "rejected" => new[] { StockRequestStatus.Rejected, StockRequestStatus.Cancelled },
        _ => new[] { StockRequestStatus.Submitted }
    };

    [HttpGet]
    public async Task<IActionResult> Index(string? tab, int? id, CancellationToken ct) =>
        View(await BuildAsync(tab, id, null, ct));

    /// <summary>The side panel alone (fetched by inventory.js when a row is clicked).</summary>
    [HttpGet]
    public async Task<IActionResult> Panel(int id, CancellationToken ct)
    {
        var request = await _views.LoadAsync(id, ct);
        if (request is null || request.Status == StockRequestStatus.Draft)
            return NotFound();
        var vm = await _views.BuildAsync(request, await _service.AccessAsync(User, request), Url, ct);
        vm.ReturnUrl = Url.Action(nameof(Index), new { tab = TabOf(request.Status), id });
        return PartialView("_Panel", vm);
    }

    private async Task<StockInboxViewModel> BuildAsync(string? tab, int? id, StockResult? failed, CancellationToken ct)
    {
        var warehouseId = await _ledger.MainWarehouseIdAsync(ct);
        var warehouse = await _context.StockLocations.AsNoTracking().FirstAsync(l => l.Id == warehouseId, ct);
        var vm = new StockInboxViewModel
        {
            Tab = Tabs.Contains(tab) ? tab! : "new",
            Kpis = await StockRequestQueries.InboxKpisAsync(_context, warehouseId, ct),
            WarehouseName = InventoryText.LocationName(warehouse),
            SelectedId = id
        };
        var sent = _context.StockRequests.AsNoTracking().Where(r => r.Status != StockRequestStatus.Draft);
        foreach (var t in Tabs)
        {
            var statuses = StatusesOf(t);
            vm.TabCounts[t] = await sent.CountAsync(r => statuses.Contains(r.Status), ct);
        }

        var tabStatuses = StatusesOf(vm.Tab);
        var english = UiLanguage.IsEnglish;
        var q = sent.Where(r => tabStatuses.Contains(r.Status));
        // open tabs: urgent first, then oldest first (a queue); closed tabs: newest first
        q = vm.Tab is "new" or "preparing"
            ? q.OrderByDescending(r => r.Priority == StockRequestPriority.Urgent).ThenBy(r => r.NeededBy == null).ThenBy(r => r.NeededBy).ThenBy(r => r.SubmittedAt)
            : q.OrderByDescending(r => r.Id);
        var rows = await q.Take(200).Select(r => new
        {
            r.Id, r.Number, Branch = english && r.Branch.NameEn != null ? r.Branch.NameEn : r.Branch.Name, r.Kind, r.Priority, r.Status,
            Lines = r.Lines.Count, r.NeededBy, r.SubmittedAt, r.CreatedAt
        }).ToListAsync(ct);
        vm.Rows = rows.Select(r => new StockRequestRow
        {
            Id = r.Id, Number = r.Number, BranchName = r.Branch, Kind = r.Kind, Priority = r.Priority, Status = r.Status, Lines = r.Lines,
            NeededBy = r.NeededBy, SubmittedAt = r.SubmittedAt, CreatedAt = r.CreatedAt,
            AfterExtraCutoff = r.Kind == StockRequestKind.Extra && r.SubmittedAt is DateTime at && _options.IsAfterExtraCutoff(AppClock.ToBusinessTime(at))
        }).ToList();

        vm.SelectedId ??= vm.Rows.FirstOrDefault()?.Id;
        if (vm.SelectedId is int sel)
        {
            var request = await _views.LoadAsync(sel, ct);
            if (request is not null && request.Status != StockRequestStatus.Draft)
            {
                vm.Panel = await _views.BuildAsync(request, await _service.AccessAsync(User, request), Url, ct);
                vm.Panel.ReturnUrl = Url.Action(nameof(Index), new { tab = vm.Tab, id = sel });
                if (failed is not null)
                    vm.Panel.ErrorMessages = failed.Errors.ToList();
            }
        }
        return vm;
    }

    // ===================================================================== actions

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, Dictionary<int, decimal?>? approved, CancellationToken ct) =>
        await ResultAsync(id, await _service.ApproveAsync(User, id, approved ?? new(), ct), "preparing", ct, keepTyped: approved, field: "approved");

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, string? reason, CancellationToken ct) =>
        await ResultAsync(id, await _service.RejectAsync(User, id, reason, ct), "rejected", ct);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Ship(int id, Dictionary<int, decimal?>? sent, CancellationToken ct) =>
        await ResultAsync(id, await _service.ShipAsync(User, id, sent ?? new(), ct), "shipped", ct, keepTyped: sent, field: "sent");

    private async Task<IActionResult> ResultAsync(int id, StockResult result, string successTab, CancellationToken ct,
        Dictionary<int, decimal?>? keepTyped = null, string? field = null)
    {
        if (result.Status == 403) return Forbid();
        if (result.Status == 404) return NotFound();
        if (result.Ok)
        {
            TempData["ToastSuccess"] = result.Message;
            return RedirectToAction(nameof(Index), new { tab = successTab, id });
        }

        // refused: the inbox again on the order's current tab, the panel open with the reason (+ what was typed)
        var status = await _context.StockRequests.AsNoTracking().Where(r => r.Id == id).Select(r => r.Status).FirstAsync(ct);
        var vm = await BuildAsync(TabOf(status), id, result, ct);
        if (vm.Panel is not null && keepTyped is not null)
            foreach (var line in vm.Panel.Lines)
                if (keepTyped.TryGetValue(line.LineId, out var v))
                {
                    if (field == "approved") line.Approved = v;
                    else line.Sent = v;
                }
        Response.StatusCode = result.Status;
        return View(nameof(Index), vm);
    }
}
