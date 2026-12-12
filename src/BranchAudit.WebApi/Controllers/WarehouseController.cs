using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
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
/// 2026-11-22: Inventory — «رصيد المخزن» (main warehouse): balances by section with the minimum and «تحت الحد», the
/// movement history, and three actions (ManageWarehouseStock): «استلام من مورد» (+), «تسوية جرد» (the counted quantity →
/// ± difference, reason required), «هالك» (−). Every change goes through IStockLedgerService (Serializable; never negative).
/// </summary>
[Authorize(Policy = Policies.ViewWarehouse)]
public class WarehouseController : Controller
{
    private const int MovementLimit = 300;

    private readonly IApplicationDbContext _context;
    private readonly IStockLedgerService _ledger;
    private readonly IAuthorizationService _authorization;
    private readonly UserManager<ApplicationUser> _users;

    public WarehouseController(IApplicationDbContext context, IStockLedgerService ledger, IAuthorizationService authorization, UserManager<ApplicationUser> users)
    {
        _context = context;
        _ledger = ledger;
        _authorization = authorization;
        _users = users;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<IActionResult> Index(string? q, int? sectionId, bool low, CancellationToken ct) =>
        View(await BuildAsync(q, sectionId, low, null, null, new List<string>(), ct));

    private async Task<WarehouseViewModel> BuildAsync(string? q, int? sectionId, bool low, string? openForm, StockActionInput? action,
        List<string> errors, CancellationToken ct)
    {
        var warehouseId = await _ledger.MainWarehouseIdAsync(ct);
        var warehouse = await _context.StockLocations.AsNoTracking().FirstAsync(l => l.Id == warehouseId, ct);
        var sections = await _context.ItemSections.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync(ct);
        var items = await _context.InventoryItems.AsNoTracking().Where(i => i.IsActive).OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct);
        var balances = await StockRequestQueries.BalancesAsync(_context, warehouseId, null, ct);

        var vm = new WarehouseViewModel
        {
            Q = q?.Trim(), SectionId = sectionId, LowOnly = low, OpenForm = openForm, Action = action, ErrorMessages = errors,
            WarehouseName = InventoryText.LocationName(warehouse),
            CanManage = (await _authorization.AuthorizeAsync(User, Policies.ManageWarehouseStock)).Succeeded,
            Sections = sections.Select(s => new OptionItem(s.Id, InventoryText.SectionName(s))).ToList()
        };

        WarehouseRow Row(BranchAudit.Domain.Entities.InventoryItem i)
        {
            var qty = balances.GetValueOrDefault(i.Id);
            return new WarehouseRow
            {
                ItemId = i.Id, Name = InventoryText.ItemName(i), ErpCode = i.ErpCode, UomText = i.UomText, Quantity = qty,
                Min = i.MinWarehouseQty, BelowMin = StockRequestQueries.IsBelowMin(qty, i.MinWarehouseQty)
            };
        }

        var all = items.Select(i => (Item: i, Row: Row(i))).ToList();
        vm.ItemCount = all.Count;
        vm.WithStock = all.Count(x => x.Row.Quantity > 0);
        vm.BelowMin = all.Count(x => x.Row.BelowMin);
        vm.Picker = sections.Select(s => new WarehouseSectionGroup
        {
            Name = InventoryText.SectionName(s),
            Items = all.Where(x => x.Item.SectionId == s.Id).Select(x => x.Row).ToList()
        }).Where(g => g.Items.Count > 0).ToList();

        var shown = all.AsEnumerable();
        if (sectionId is int sid) shown = shown.Where(x => x.Item.SectionId == sid);
        if (low) shown = shown.Where(x => x.Row.BelowMin);
        if (!string.IsNullOrEmpty(vm.Q))
            shown = shown.Where(x => x.Row.Name.Contains(vm.Q, StringComparison.OrdinalIgnoreCase)
                || (x.Item.ErpCode?.Contains(vm.Q, StringComparison.OrdinalIgnoreCase) ?? false));
        var list = shown.ToList();
        vm.Groups = sections.Select(s => new WarehouseSectionGroup
        {
            Name = InventoryText.SectionName(s),
            Items = list.Where(x => x.Item.SectionId == s.Id).Select(x => x.Row).ToList()
        }).Where(g => g.Items.Count > 0).ToList();
        return vm;
    }

    // ===================================================================== actions

    [Authorize(Policy = Policies.ManageWarehouseStock)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Receive(StockActionInput input, CancellationToken ct) => PostAsync("receive", input, ct);

    [Authorize(Policy = Policies.ManageWarehouseStock)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Adjust(StockActionInput input, CancellationToken ct) => PostAsync("adjust", input, ct);

    [Authorize(Policy = Policies.ManageWarehouseStock)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Wastage(StockActionInput input, CancellationToken ct) => PostAsync("wastage", input, ct);

    private async Task<IActionResult> PostAsync(string kind, StockActionInput input, CancellationToken ct)
    {
        var errors = new List<string>();
        if (!ModelState.IsValid)
            errors.Add(UiText.T("فيه قيم مش أرقام صحيحة — راجع الخانات."));
        var item = input.ItemId is int itemId
            ? await _context.InventoryItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.IsActive, ct)
            : null;
        if (item is null)
            errors.Add(UiText.T("اختار الصنف."));
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        var reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim();
        if (note?.Length > 500) errors.Add(UiText.T("الملاحظة أطول من 500 حرف."));
        if (reference?.Length > 100) errors.Add(UiText.T("المرجع أطول من 100 حرف."));

        if (kind == "adjust")
        {
            if (input.Counted is not decimal counted || !StockRequestRules.IsValidQuantity(counted))
                errors.Add(UiText.T("اكتب الكمية الفعلية بعد الجرد (رقم موجب، لحد 3 أرقام عشرية)."));
            if (note is null)
                errors.Add(UiText.T("سبب التسوية مطلوب."));
        }
        else if (input.Quantity is not decimal qty || qty <= 0 || !StockRequestRules.IsValidQuantity(qty))
            errors.Add(UiText.T("الكمية لازم تكون رقم أكبر من صفر (لحد 3 أرقام عشرية)."));

        if (errors.Count > 0)
            return View(nameof(Index), await BuildAsync(null, null, false, kind, input, errors, ct));

        var warehouseId = await _ledger.MainWarehouseIdAsync(ct);
        await using var tx = await _ledger.BeginAsync(ct);
        try
        {
            StockPosting? posting;
            if (kind == "adjust")
            {
                // the difference against the balance read INSIDE the transaction (locked by the ledger read)
                var current = await _context.StockBalances.Where(b => b.LocationId == warehouseId && b.ItemId == item!.Id)
                    .Select(b => (decimal?)b.Quantity).FirstOrDefaultAsync(ct) ?? 0m;
                var delta = input.Counted!.Value - current;
                posting = delta == 0 ? null : new StockPosting(item!.Id, warehouseId, delta, StockMovementType.Adjustment, note, reference);
            }
            else
            {
                posting = new StockPosting(item!.Id, warehouseId, kind == "receive" ? input.Quantity!.Value : -input.Quantity!.Value,
                    kind == "receive" ? StockMovementType.SupplierReceipt : StockMovementType.Wastage, note, reference);
            }

            if (posting is null)
            {
                TempData["ToastSuccess"] = UiText.T("الرصيد مطابق للجرد — مفيش تسوية.");
                return RedirectToAction(nameof(Index));
            }
            await _ledger.PostAsync(new[] { posting }, UserId, ct);
            await _context.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (InsufficientStockException ex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return View(nameof(Index), await BuildAsync(null, null, false, kind, input, new List<string>
            {
                UiText.T("الكمية أكبر من رصيد «{0}» ({1}).", InventoryText.ItemName(item!), InventoryText.Qty(ex.Available))
            }, ct));
        }
        catch (Exception ex) when (ex is DbUpdateException || ex is Microsoft.Data.SqlClient.SqlException { Number: 1205 }
                                   || ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 1205 })
        {
            // a concurrent change of the same balance (unique row / deadlock victim) — nothing was saved
            return View(nameof(Index), await BuildAsync(null, null, false, kind, input,
                new List<string> { UiText.T("الرصيد اتغيّر من شوية — حدّث الصفحة وجرّب تاني.") }, ct));
        }

        TempData["ToastSuccess"] = kind switch
        {
            "receive" => UiText.T("تم استلام {0} {1} من «{2}».", InventoryText.Qty(input.Quantity!.Value), item!.UomText, InventoryText.ItemName(item)),
            "wastage" => UiText.T("تم تسجيل هالك {0} {1} من «{2}».", InventoryText.Qty(input.Quantity!.Value), item!.UomText, InventoryText.ItemName(item)),
            _ => UiText.T("تمت تسوية «{0}» على {1}.", InventoryText.ItemName(item!), InventoryText.Qty(input.Counted!.Value))
        };
        return RedirectToAction(nameof(Index));
    }

    // ===================================================================== history

    [HttpGet]
    public async Task<IActionResult> Movements(int? itemId, StockMovementType? type, CancellationToken ct)
    {
        var warehouseId = await _ledger.MainWarehouseIdAsync(ct);
        var warehouse = await _context.StockLocations.AsNoTracking().FirstAsync(l => l.Id == warehouseId, ct);
        var q = _context.StockMovements.AsNoTracking().Where(m => m.LocationId == warehouseId);
        if (itemId is int iid) q = q.Where(m => m.ItemId == iid);
        if (type is StockMovementType t && Enum.IsDefined(t)) q = q.Where(m => m.Type == t);
        var rows = await q.OrderByDescending(m => m.Id).Take(MovementLimit)
            .Select(m => new
            {
                m.CreatedAt, m.BusinessDate, m.Item.Name, m.Item.NameEn, m.Item.UomText, m.Type, m.Quantity, m.BalanceAfter,
                m.StockRequestId, Number = m.StockRequest != null ? m.StockRequest.Number : null, m.Reference, m.Note, m.UserId
            }).ToListAsync(ct);
        var userIds = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await _users.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email }).ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email ?? "" : u.FullName, ct);

        var picker = await _context.InventoryItems.AsNoTracking().OrderBy(i => i.Section.SortOrder).ThenBy(i => i.SortOrder)
            .Select(i => new { i.Id, i.Name, i.NameEn, i.UomText, Section = i.Section.Name, SectionEn = i.Section.NameEn }).ToListAsync(ct);
        var vm = new MovementsViewModel
        {
            ItemId = itemId, Type = type, Limit = MovementLimit, WarehouseName = InventoryText.LocationName(warehouse),
            ItemName = itemId is int sel ? picker.Where(p => p.Id == sel).Select(p => UiLanguage.Pick(p.Name, p.NameEn)).FirstOrDefault() : null,
            Picker = picker.GroupBy(p => UiLanguage.Pick(p.Section, p.SectionEn)).Select(g => new WarehouseSectionGroup
            {
                Name = g.Key,
                Items = g.Select(p => new WarehouseRow { ItemId = p.Id, Name = UiLanguage.Pick(p.Name, p.NameEn), UomText = p.UomText }).ToList()
            }).ToList(),
            Rows = rows.Select(r => new MovementRow
            {
                CreatedAt = r.CreatedAt, BusinessDate = r.BusinessDate, ItemName = UiLanguage.Pick(r.Name, r.NameEn), UomText = r.UomText,
                Type = r.Type, Quantity = r.Quantity, BalanceAfter = r.BalanceAfter, StockRequestId = r.StockRequestId,
                RequestNumber = r.Number, Reference = r.Reference, Note = r.Note, UserName = names.GetValueOrDefault(r.UserId, "")
            }).ToList()
        };
        return View(vm);
    }
}
