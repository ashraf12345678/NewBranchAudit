using System.Globalization;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Menu;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>Status 200 saved (Message) · 202 asks to confirm (Again.PendingConfirm) · 400 errors (Again.ErrorMessages) · 403 · 409.</summary>
public sealed record BranchMenuSaveResult(int Status, string? Message, BranchMenuViewModel? Again);

public interface IBranchMenuService
{
    /// <summary>The branches the user controls (ManageBranchMenu scope), own branches first.</summary>
    Task<List<OptionItem>> BranchesAsync(ClaimsPrincipal user, CancellationToken ct);

    /// <summary>«منيو الفرع» of one branch. Null = outside the user's ManageBranchMenu scope (403).</summary>
    Task<BranchMenuViewModel?> BuildAsync(ClaimsPrincipal user, int branchId, string? filter, CancellationToken ct);

    /// <summary>Saves availability + prices. Status 200 / 400 (errors) / 403. When a price is outside ±X% of the HQ price and
    /// the input is not confirmed, nothing is saved and <c>PendingConfirm</c> comes back (status 202).</summary>
    Task<BranchMenuSaveResult> SaveAsync(ClaimsPrincipal user, BranchMenuInput input, CancellationToken ct);

    /// <summary>«إعادة الضبط لمنيو الشركة»: removes every branch row (all available, HQ prices).</summary>
    Task<StockResult> ResetAsync(ClaimsPrincipal user, int branchId, CancellationToken ct);

    /// <summary>«أسعار مختلفة عن الرئيس» over the user's ManageBranchMenu scope.</summary>
    Task<PriceDeviationsViewModel> DeviationsAsync(ClaimsPrincipal user, CancellationToken ct);
}

/// <summary>
/// 2026-11-28: THE only writer of MenuBranchProduct / MenuBranchProductSize (menu & recipes, phase 3). A branch controls
/// availability and the price per size ONLY — never names, recipes, categories or sizes. Permission + branch scope =
/// ManageBranchMenu through IOrgScopeService (مدير فرع «فروعه», مدير الجودة الكل). Costs only for MenuAccess.CanSeeCostsAsync.
/// Storage keeps only what differs from HQ: an available product has no row; a price equal to the HQ price (or empty) has no
/// row. A price outside ±Menu:BranchPriceWarnPercent asks for confirmation — never blocks. Products off at HQ
/// (MenuQueries.HqAvailableProducts) are not on the page and cannot be posted.
/// </summary>
public class BranchMenuService : IBranchMenuService
{
    private readonly IApplicationDbContext _context;
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IStockRequestService _requests;
    private readonly IMenuMetricsService _metrics;

    public BranchMenuService(IApplicationDbContext context, IAuthorizationService authorization, IOrgScopeService scope,
        IStockRequestService requests, IMenuMetricsService metrics)
    {
        _context = context;
        _authorization = authorization;
        _scope = scope;
        _requests = requests;
        _metrics = metrics;
    }

    private static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    private async Task<bool> CoversAsync(ClaimsPrincipal user, int branchId) =>
        (await _authorization.AuthorizeAsync(user, Policies.ManageBranchMenu)).Succeeded
        && (await _scope.ScopeAsync(user, Policies.ManageBranchMenu)).AllowsBranch(branchId);

    public Task<List<OptionItem>> BranchesAsync(ClaimsPrincipal user, CancellationToken ct) =>
        _requests.BranchesForAsync(user, Policies.ManageBranchMenu, ct);

    public async Task<BranchMenuViewModel?> BuildAsync(ClaimsPrincipal user, int branchId, string? filter, CancellationToken ct)
    {
        if (!await CoversAsync(user, branchId))
            return null;
        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId && b.IsActive, ct);
        if (branch is null)
            return null;
        var canSeeCosts = await MenuAccess.CanSeeCostsAsync(_authorization, user);
        var effective = await MenuQueries.ForBranchAsync(_context, branchId, ct);
        var costs = canSeeCosts ? (await _metrics.ProductsAsync(ct)).SelectMany(p => p.Sizes).ToDictionary(s => s.SizeId, s => s.Cost.Total) : new Dictionary<int, decimal?>();
        var products = await MenuQueries.HqAvailableProducts(_context).AsNoTracking().Include(p => p.Category).Include(p => p.Sizes)
            .OrderBy(p => p.Category.SortOrder).ThenBy(p => p.CategoryId).ThenBy(p => p.SortOrder).ThenBy(p => p.Id).ToListAsync(ct);
        var settings = await _metrics.SettingsAsync(ct);
        var rows = products.Select(p =>
        {
            var sizes = p.Sizes.Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
            return new BranchMenuRow
            {
                ProductId = p.Id, Name = MenuText.ProductName(p), Category = MenuText.CategoryName(p.Category),
                Available = sizes.Count > 0 && effective[sizes[0].Id].BranchAvailable,
                Sizes = sizes.Select(s =>
                {
                    var e = effective[s.Id];
                    return new BranchMenuSizeRow
                    {
                        SizeId = s.Id, Name = MenuText.SizeName(s), HqPrice = e.HqPrice, BranchPrice = e.BranchPrice,
                        InputText = MenuText.Amount(e.Price), Cost = costs.GetValueOrDefault(s.Id),
                        OutsideBand = e.BranchPrice is decimal bp && RecipeCosting.IsOutsideWarnBand(e.HqPrice, bp, settings.Options.BranchPriceWarnPercent)
                    };
                }).ToList()
            };
        }).Where(r => r.Sizes.Count > 0).ToList();
        return new BranchMenuViewModel
        {
            Branches = await BranchesAsync(user, ct),
            BranchId = branchId,
            BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
            Filter = filter is "available" or "hidden" or "custom" ? filter : "all",
            CanSeeCosts = canSeeCosts,
            CanSeeDeviations = (await _scope.ScopeAsync(user, Policies.ManageBranchMenu)).IsAll,
            Settings = settings,
            Rows = rows
        };
    }

    public async Task<BranchMenuSaveResult> SaveAsync(ClaimsPrincipal user, BranchMenuInput input, CancellationToken ct)
    {
        var vm = await BuildAsync(user, input.BranchId, null, ct);
        if (vm is null)
            return new BranchMenuSaveResult(403, null, null);

        var errors = new List<string>();
        var warnings = new List<string>();
        var onPage = vm.Rows.ToDictionary(r => r.ProductId);
        var posted = input.Products.Where(onPage.ContainsKey).ToHashSet();
        var available = input.Available.ToHashSet();
        var desiredPrice = new Dictionary<int, decimal?>(); // size id → branch price (null = HQ)
        foreach (var row in vm.Rows.Where(r => posted.Contains(r.ProductId)))
        {
            row.Available = available.Contains(row.ProductId);
            foreach (var s in row.Sizes)
            {
                var text = input.Price.GetValueOrDefault(s.SizeId)?.Trim();
                s.InputText = text ?? string.Empty;
                if (string.IsNullOrEmpty(text)) { desiredPrice[s.SizeId] = null; s.BranchPrice = null; s.OutsideBand = false; continue; }
                if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var price) || !MenuRules.IsValidPrice(price))
                {
                    errors.Add(UiText.T("سعر «{0} — {1}» لازم يكون رقم موجب (لحد رقمين عشريين).", row.Name, s.Name));
                    continue;
                }
                s.BranchPrice = price == s.HqPrice ? null : price;
                desiredPrice[s.SizeId] = s.BranchPrice;
                s.OutsideBand = s.BranchPrice is decimal bp && RecipeCosting.IsOutsideWarnBand(s.HqPrice, bp, vm.Settings.Options.BranchPriceWarnPercent);
                if (s.OutsideBand)
                    warnings.Add(UiText.T("«{0} — {1}»: {2} بدل {3} ({4})", row.Name, s.Name, MenuText.Amount(price), MenuText.Amount(s.HqPrice),
                        MenuText.SignedPercent(RecipeCosting.DeviationPercent(s.HqPrice, price))));
            }
        }
        if (errors.Count > 0)
        {
            vm.ErrorMessages = errors.Distinct().ToList();
            return new BranchMenuSaveResult(400, null, vm);
        }
        // only warn about prices that are NEW or changed — an already-saved deviation was confirmed before
        var saved = await _context.MenuBranchProductSizes.AsNoTracking().Where(m => m.BranchId == input.BranchId).ToDictionaryAsync(m => m.SizeId, m => m.PriceOverride, ct);
        var newWarnings = vm.Rows.Where(r => posted.Contains(r.ProductId)).SelectMany(r => r.Sizes)
            .Any(s => s.OutsideBand && saved.GetValueOrDefault(s.SizeId) != s.BranchPrice);
        if (newWarnings && !input.ConfirmDeviation)
        {
            vm.PendingConfirm = warnings;
            return new BranchMenuSaveResult(202, null, vm);
        }

        var userId = UserId(user);
        var now = DateTime.UtcNow;
        var rowsP = await _context.MenuBranchProducts.Where(m => m.BranchId == input.BranchId && posted.Contains(m.ProductId)).ToDictionaryAsync(m => m.ProductId, ct);
        foreach (var pid in posted)
        {
            var want = available.Contains(pid);
            rowsP.TryGetValue(pid, out var row);
            if (want && row is not null) _context.MenuBranchProducts.Remove(row);
            else if (!want && row is null)
                _context.MenuBranchProducts.Add(new MenuBranchProduct { BranchId = input.BranchId, ProductId = pid, IsAvailable = false, UpdatedAt = now, UpdatedBy = userId });
        }
        var sizeIds = desiredPrice.Keys.ToList();
        var rowsS = await _context.MenuBranchProductSizes.Where(m => m.BranchId == input.BranchId && sizeIds.Contains(m.SizeId)).ToDictionaryAsync(m => m.SizeId, ct);
        foreach (var (sid, price) in desiredPrice)
        {
            rowsS.TryGetValue(sid, out var row);
            if (price is null) { if (row is not null) _context.MenuBranchProductSizes.Remove(row); }
            else if (row is null)
                _context.MenuBranchProductSizes.Add(new MenuBranchProductSize { BranchId = input.BranchId, SizeId = sid, PriceOverride = price, UpdatedAt = now, UpdatedBy = userId });
            else if (row.PriceOverride != price)
            {
                row.PriceOverride = price;
                row.UpdatedAt = now;
                row.UpdatedBy = userId;
            }
        }
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return new BranchMenuSaveResult(409, UiText.T("فيه حد عدّل منيو الفرع في نفس الوقت — حدّث الصفحة وجرّب تاني."), null);
        }
        return new BranchMenuSaveResult(200, UiText.T("تم حفظ منيو {0}.", vm.BranchName), null);
    }

    public async Task<StockResult> ResetAsync(ClaimsPrincipal user, int branchId, CancellationToken ct)
    {
        if (!await CoversAsync(user, branchId))
            return StockResult.Forbidden();
        var p = await _context.MenuBranchProducts.Where(m => m.BranchId == branchId).ToListAsync(ct);
        var s = await _context.MenuBranchProductSizes.Where(m => m.BranchId == branchId).ToListAsync(ct);
        _context.MenuBranchProducts.RemoveRange(p);
        _context.MenuBranchProductSizes.RemoveRange(s);
        await _context.SaveChangesAsync(ct);
        return StockResult.Done(branchId, UiText.T("رجع منيو الفرع لمنيو الشركة (كل المنتجات متاحة بسعر الشركة)."));
    }

    public async Task<PriceDeviationsViewModel> DeviationsAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var settings = await _metrics.SettingsAsync(ct);
        var branches = await BranchesAsync(user, ct);
        var ids = branches.Select(b => b.Id).ToList();
        var names = branches.ToDictionary(b => b.Id, b => b.Label);
        var prices = await _context.MenuBranchProductSizes.AsNoTracking().Include(m => m.Size).ThenInclude(s => s.Product).ThenInclude(p => p.Category)
            .Where(m => ids.Contains(m.BranchId) && m.PriceOverride != null).ToListAsync(ct);
        var rows = prices
            .Where(m => MenuQueries.IsHqAvailable(m.Size.Product, m.Size.Product.Category, m.Size) && m.PriceOverride != m.Size.BasePrice)
            .Select(m => new PriceDeviationRow(m.BranchId, names[m.BranchId], m.Size.ProductId, MenuText.ProductName(m.Size.Product), MenuText.SizeName(m.Size),
                m.Size.BasePrice, m.PriceOverride!.Value, RecipeCosting.DeviationPercent(m.Size.BasePrice, m.PriceOverride.Value),
                RecipeCosting.IsOutsideWarnBand(m.Size.BasePrice, m.PriceOverride.Value, settings.Options.BranchPriceWarnPercent)))
            .OrderBy(r => r.Branch).ThenBy(r => r.Product).ThenBy(r => r.Size).ToList();
        var hidden = await _context.MenuBranchProducts.AsNoTracking()
            .Where(m => ids.Contains(m.BranchId) && !m.IsAvailable && m.Product.IsActive && m.Product.Category.IsActive)
            .GroupBy(m => m.BranchId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return new PriceDeviationsViewModel
        {
            Settings = settings,
            Rows = rows,
            BranchCount = rows.Select(r => r.BranchId).Distinct().Count(),
            Hidden = hidden.Select(h => new HiddenCountRow(h.Key, names[h.Key], h.Count)).OrderBy(h => h.Branch).ToList()
        };
    }
}
