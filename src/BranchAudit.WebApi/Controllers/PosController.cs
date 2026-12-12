using System.Security.Claims;
using BranchAudit.Application.Menu;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using BranchAudit.WebApi.Services.Pos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-12-01: «نقطة البيع» — the cashier screen (own full-screen layout, Views/Pos/_PosLayout): Index (pos-1/2/3/4/6 —
/// selling, size picker, payment sheet, success + receipt), OpenShift (the free-shift picker), the JSON endpoints of the
/// cart (Submit = hold / pay, Resume, CancelHeld, Stats, Held, Catalog), ProductImage, Close (pos-5, linked to the Sales
/// module), Receipt (80 mm print page) + Reprint. Every rule is in the POS services (PosOrderService / PosShiftService);
/// this controller only maps results. JSON requests carry the antiforgery header (RequestVerificationToken).
/// </summary>
[Authorize]
public class PosController : Controller
{
    private readonly IPosAccess _access;
    private readonly IPosOrderService _orders;
    private readonly IPosShiftService _shiftService;
    private readonly IPosShiftGateway _shifts;
    private readonly IPosCatalog _catalog;
    private readonly IPosQueries _queries;
    private readonly IMoneySettingsService _money;
    private readonly ISalesMetricsService _names;
    private readonly MenuOptions _menu;
    private readonly ICompanyLogoService _company;
    private readonly CompanyOptions _companyOptions;
    private readonly BranchAudit.Application.Common.Interfaces.IApplicationDbContext _context;

    public PosController(IPosAccess access, IPosOrderService orders, IPosShiftService shiftService, IPosShiftGateway shifts, IPosCatalog catalog,
        IPosQueries queries, IMoneySettingsService money, ISalesMetricsService names, IOptions<MenuOptions> menu, ICompanyLogoService company,
        IOptions<CompanyOptions> companyOptions, BranchAudit.Application.Common.Interfaces.IApplicationDbContext context)
    {
        _access = access;
        _orders = orders;
        _shiftService = shiftService;
        _shifts = shifts;
        _catalog = catalog;
        _queries = queries;
        _money = money;
        _names = names;
        _menu = menu.Value;
        _company = company;
        _companyOptions = companyOptions.Value;
        _context = context;
    }

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    // ===================================================================== the screen

    [Authorize(Policy = Policies.UsePos)]
    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, CancellationToken ct)
    {
        var sell = await _access.SellBranchesAsync(User, ct);
        if (sell.Count == 0)
        {
            // not a POS branch: the cashier keeps the manual «تسجيل الشيفت» (the landing page sends UsePos holders here first)
            if (await _access.HoldsAsync(User, Policies.EnterSales))
                return RedirectToAction("Index", "SalesEntry", branchId is null ? null : new { branchId });
            return View("NotEnabled");
        }
        int branch;
        if (branchId is int requested)
        {
            if (sell.All(b => b.Id != requested))
                return Forbid();
            branch = requested;
        }
        else
        {
            // the branch of my open shift first, else the first POS branch in scope
            branch = sell[0].Id;
            foreach (var b in sell)
                if (await _shifts.OpenShiftOfAsync(UserId, b.Id, ct) is not null) { branch = b.Id; break; }
        }

        var (shift, problem) = await _orders.CashierShiftAsync(User, branch, ct);
        var names = await _names.UserNamesAsync(new[] { UserId }, ct);
        var vm = new PosScreenViewModel
        {
            BranchId = branch,
            BranchName = sell.First(b => b.Id == branch).Label,
            Branches = sell,
            CashierName = names.GetValueOrDefault(UserId, string.Empty),
            BusinessDay = _shifts.BusinessDay(),
            Money = await _money.GetAsync(ct),
            PricesIncludeVat = _menu.PricesIncludeVat,
            CanSeeOrders = true
        };
        if (shift is null)
        {
            var chips = await _shifts.ChipsAsync(branch, UserId, ct);
            var taken = await _names.UserNamesAsync(chips.Where(c => c.CashierUserId is not null).Select(c => c.CashierUserId!), ct);
            vm.Chips = chips.Select(c => new PosShiftChipView(c.Shift, SalesText.Shift(c.Shift), c.IsFree, c.IsMine,
                c.CashierUserId is string u ? taken.GetValueOrDefault(u) : null)).ToList();
            return View(vm);
        }
        vm.Shift = shift;
        vm.ShiftName = SalesText.Shift(shift.Shift);
        vm.OpenedAt = PosText.Time(shift.OpenedAtUtc);
        vm.Problem = problem?.Error; // a returned shift: no new sales
        vm.Catalog = await _catalog.ForBranchAsync(branch, ct);
        vm.Apps = (await _shifts.AppsAsync(ct)).Where(a => a.HasRate).ToList();
        vm.Methods = await _shifts.PaymentMethodsAsync(ct);
        vm.Stats = await _orders.StatsAsync(shift.ShiftEntryId, ct);
        return View(vm);
    }

    [Authorize(Policy = Policies.UsePos)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OpenShift(int branchId, SalesShift shift, CancellationToken ct)
    {
        var r = await _shiftService.OpenAsync(User, branchId, shift, ct);
        if (r.Status == 403)
            return Forbid();
        if (r.Ok)
            TempData["ToastSuccess"] = UiText.T("تم فتح الشيفت {0} — بالتوفيق.", SalesText.Shift(shift));
        else
            TempData["ToastError"] = r.Error;
        return RedirectToAction(nameof(Index), new { branchId });
    }

    // ===================================================================== JSON (cart)

    [Authorize(Policy = Policies.UsePos)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Submit([FromBody] PosSubmitInput input, CancellationToken ct) =>
        input is null ? BadRequest() : Answer(await _orders.SubmitAsync(User, input, ct));

    [Authorize(Policy = Policies.UsePos)]
    [HttpGet]
    public async Task<IActionResult> Resume(int id, CancellationToken ct) => Answer(await _orders.ResumeAsync(User, id, ct));

    [Authorize(Policy = Policies.UsePos)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelHeld(int id, CancellationToken ct) => Answer(await _orders.CancelHeldAsync(User, id, ct));

    /// <summary>The top bar of the cashier's OWN shift («مبيعات شيفتك» / «طلباتك») + held count — never anyone else's.</summary>
    [Authorize(Policy = Policies.UsePos)]
    [HttpGet]
    public async Task<IActionResult> Stats(int branchId, CancellationToken ct)
    {
        var (shift, problem) = await _orders.CashierShiftAsync(User, branchId, ct);
        if (shift is null)
            return Answer(problem!);
        var s = await _orders.StatsAsync(shift.ShiftEntryId, ct);
        Response.Headers.CacheControl = "no-store";
        return Json(new { ok = true, sales = s.Sales, orders = s.Orders, held = s.Held });
    }

    [Authorize(Policy = Policies.UsePos)]
    [HttpGet]
    public async Task<IActionResult> Held(int branchId, CancellationToken ct)
    {
        var (shift, problem) = await _orders.CashierShiftAsync(User, branchId, ct);
        if (shift is null)
            return Answer(problem!);
        var list = await _queries.HeldAsync(shift.ShiftEntryId, ct);
        Response.Headers.CacheControl = "no-store";
        return Json(new { ok = true, orders = list.Select(o => new { id = o.Id, number = o.Number, total = o.Total, time = o.Time, channel = o.Channel }) });
    }

    /// <summary>Fresh prices / availability (after «prices_changed», or a periodic refresh).</summary>
    [Authorize(Policy = Policies.UsePos)]
    [HttpGet]
    public async Task<IActionResult> Catalog(int branchId, CancellationToken ct)
    {
        if (!await _access.CoversAsync(User, Policies.UsePos, branchId))
            return Forbid();
        Response.Headers.CacheControl = "no-store";
        return Json(CatalogJson(await _catalog.ForBranchAsync(branchId, ct)));
    }

    public static object CatalogJson(PosCatalogData c) => new
    {
        categories = c.Categories.Select(x => new { id = x.Id, name = UiLanguage.Pick(x.Name, x.NameEn) }),
        products = c.Products.Select(p => new
        {
            id = p.ProductId, categoryId = p.CategoryId, name = UiLanguage.Pick(p.Name, p.NameEn), hasImage = p.HasImage, available = p.IsAvailable,
            sizes = p.Sizes.Select(s => new { id = s.SizeId, name = UiLanguage.Pick(s.SizeName, s.SizeNameEn), price = s.Price, available = s.IsAvailable })
        })
    };

    [Authorize(Policy = Policies.UsePos)]
    [HttpGet]
    public async Task<IActionResult> ProductImage(int id, CancellationToken ct)
    {
        var img = await _catalog.ProductImageAsync(id, ct);
        if (img is null)
            return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return PhysicalFile(img.Value.Path, img.Value.ContentType);
    }

    private IActionResult Answer(PosResult r)
    {
        Response.Headers.CacheControl = "no-store";
        return StatusCode(r.Status, new
        {
            ok = r.Ok, error = r.Error, code = r.Code, orderId = r.OrderId, number = r.Number,
            subtotal = r.Subtotal, vat = r.Vat, total = r.Total, change = r.Change, data = r.Data
        });
    }

    // ===================================================================== shift close (pos-5)

    [Authorize(Policy = Policies.UsePos)]
    [HttpGet]
    public async Task<IActionResult> Close(int branchId, CancellationToken ct)
    {
        var vm = await _shiftService.BuildCloseAsync(User, branchId, ct);
        if (vm is null)
            return Forbid();
        if (vm.NoShift)
            return RedirectToAction(nameof(Index), new { branchId });
        ViewData["PosStats"] = await _orders.StatsAsync(vm.ShiftId, ct);
        return View(vm);
    }

    [Authorize(Policy = Policies.UsePos)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [ActionName("Close")]
    public async Task<IActionResult> ClosePost(int branchId, decimal? countedCash, string? note, CancellationToken ct)
    {
        var r = await _shiftService.CloseAsync(User, branchId, countedCash, note, ct);
        if (r.Status == 403)
            return Forbid();
        if (r.Ok)
        {
            TempData["ToastSuccess"] = UiText.T("تم إقفال الشيفت — مدير الفرع هيراجع ويعتمد اليوم من «المبيعات اليومية».");
            return RedirectToAction(nameof(Index), new { branchId });
        }
        var vm = await _shiftService.BuildCloseAsync(User, branchId, ct);
        if (vm is null || vm.NoShift)
        {
            TempData["ToastError"] = r.Error;
            return RedirectToAction(nameof(Index), new { branchId });
        }
        vm.CountedCash = countedCash;
        vm.Note = note;
        vm.ErrorMessages.Add(r.Error ?? UiText.T("تعذّر إقفال الشيفت."));
        ViewData["PosStats"] = await _orders.StatsAsync(vm.ShiftId, ct);
        return View(vm);
    }

    // ===================================================================== receipt (pos-4, 80 mm)

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> Receipt(int id, bool copy = false, bool print = false, CancellationToken ct = default)
    {
        var order = await _queries.OrderAsync(User, id, ct);
        if (order is null)
            return NotFound();
        var settings = await PosSettingsController.LoadAsync(_context, ct);
        return View(new PosReceiptViewModel
        {
            Order = order,
            CompanyName = await CompanyOptions.ResolveNameAsync(_company, _companyOptions, ct) ?? UiText.T("رقيب"),
            LogoUrl = await _company.GetLogoUrlAsync(ct),
            Header = settings?.ReceiptHeader,
            Footer = settings?.ReceiptFooter,
            TaxNumber = settings?.TaxNumber,
            IsCopy = copy,
            AutoPrint = print,
            Money = await _money.GetAsync(ct)
        });
    }

    /// <summary>«إعادة طباعة الإيصال»: counts the copy (the receipt then prints «نسخة»).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize]
    public async Task<IActionResult> Reprint(int id, CancellationToken ct)
    {
        if (await _queries.OrderAsync(User, id, ct) is null)
            return NotFound();
        var order = await _context.PosOrders.FindAsync(new object[] { id }, ct);
        if (order is null)
            return NotFound();
        order.ReprintCount++;
        try { await _context.SaveChangesAsync(ct); }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException) { /* another reprint at the same moment — still printable */ }
        return Json(new { ok = true, url = Url.Action(nameof(Receipt), new { id, copy = true, print = true }) });
    }
}
