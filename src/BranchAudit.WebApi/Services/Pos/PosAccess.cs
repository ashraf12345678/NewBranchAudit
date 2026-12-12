using System.Globalization;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services.Pos;

/// <summary>
/// 2026-12-01: POS — who may do what (permission + branch scope per key, IOrgScopeService — never a role). Cashier work
/// (UsePos) also needs the branch switch «يستخدم نقطة البيع» ON. Every POST re-checks on the server.
/// </summary>
public interface IPosAccess
{
    Task<bool> HoldsAsync(ClaimsPrincipal user, string key);
    Task<bool> CoversAsync(ClaimsPrincipal user, string key, int branchId);

    /// <summary>Active branches in the key's scope, by name.</summary>
    Task<List<OptionItem>> BranchesAsync(ClaimsPrincipal user, string key, CancellationToken ct);

    /// <summary>The branches the user may SELL in: UsePos scope ∩ POS branches (active).</summary>
    Task<List<OptionItem>> SellBranchesAsync(ClaimsPrincipal user, CancellationToken ct);
}

public class PosAccess : IPosAccess
{
    private readonly IAuthorizationService _authorization;
    private readonly IOrgScopeService _scope;
    private readonly IApplicationDbContext _context;
    private readonly IPosBranchSwitch _switch;

    public PosAccess(IAuthorizationService authorization, IOrgScopeService scope, IApplicationDbContext context, IPosBranchSwitch @switch)
    {
        _authorization = authorization;
        _scope = scope;
        _context = context;
        _switch = @switch;
    }

    public async Task<bool> HoldsAsync(ClaimsPrincipal user, string key) => (await _authorization.AuthorizeAsync(user, key)).Succeeded;

    public async Task<bool> CoversAsync(ClaimsPrincipal user, string key, int branchId) =>
        await HoldsAsync(user, key) && (await _scope.ScopeAsync(user, key)).AllowsBranch(branchId);

    public async Task<List<OptionItem>> BranchesAsync(ClaimsPrincipal user, string key, CancellationToken ct)
    {
        if (!await HoldsAsync(user, key))
            return new();
        var spec = await _scope.ScopeAsync(user, key);
        var q = _context.Branches.AsNoTracking().Where(b => b.IsActive);
        if (!spec.IsAll)
        {
            var ids = spec.BranchIds;
            q = q.Where(b => ids.Contains(b.Id));
        }
        var english = UiLanguage.IsEnglish;
        return await q.OrderBy(b => b.Name).Select(b => new OptionItem(b.Id, english && b.NameEn != null ? b.NameEn : b.Name)).ToListAsync(ct);
    }

    public async Task<List<OptionItem>> SellBranchesAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var pos = await _switch.PosBranchIdsAsync(ct);
        return (await BranchesAsync(user, Policies.UsePos, ct)).Where(b => pos.Contains(b.Id)).ToList();
    }
}

/// <summary>2026-12-01: POS labels and formats (one place; Arabic is the resource key).</summary>
public static class PosText
{
    /// <summary>The three cart channels («داخل الفرع / سفري / توصيل»); توصيل = DirectDelivery or an app (DeliveryApps).</summary>
    public static string Channel(SalesChannel c, string? appName = null) => c switch
    {
        SalesChannel.Takeaway => UiText.T("سفري"),
        SalesChannel.DirectDelivery => UiText.T("توصيل مباشر"),
        SalesChannel.DeliveryApps => appName ?? UiText.T("تطبيقات التوصيل"),
        _ => UiText.T("داخل الفرع")
    };

    public static string Payment(SalesPaymentMethod m) => m switch
    {
        SalesPaymentMethod.Card => UiText.T("بطاقة"),
        _ => SalesText.Payment(m)
    };

    public static string Status(PosOrderStatus s, bool isRefund) => s switch
    {
        PosOrderStatus.Open => UiText.T("معلّق"),
        PosOrderStatus.Voided => UiText.T("ملغي"),
        PosOrderStatus.Cancelled => UiText.T("اتشال"),
        _ => isRefund ? UiText.T("مرتجع") : UiText.T("مدفوع")
    };

    /// <summary>A tone class of the shared pill styles (pos.css).</summary>
    public static string StatusTone(PosOrderStatus s, bool isRefund) => s switch
    {
        PosOrderStatus.Open => "is-warn",
        PosOrderStatus.Voided or PosOrderStatus.Cancelled => "is-muted",
        _ => isRefund ? "is-danger" : "is-ok"
    };

    /// <summary>The same tone on the list pages (inventory.css pills).</summary>
    public static string StatusInvTone(PosOrderStatus s, bool isRefund) => s switch
    {
        PosOrderStatus.Open => "inv-tone-warning",
        PosOrderStatus.Voided or PosOrderStatus.Cancelled => "inv-tone-muted",
        _ => isRefund ? "inv-tone-danger" : "inv-tone-success"
    };

    public static string Amount(decimal v) => MoneyText.Amount(v);

    /// <summary>«−2.00» with a real minus sign for negatives.</summary>
    public static string Signed(decimal v) => v < 0 ? "−" + MoneyText.Amount(-v) : MoneyText.Amount(v);

    public static string Time(DateTime utc) => BranchAudit.Domain.Common.AppClock.ToBusinessTime(utc).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string DateTimeText(DateTime utc) =>
        BranchAudit.Domain.Common.AppClock.ToBusinessTime(utc).ToString("yyyy-MM-dd · HH:mm", CultureInfo.InvariantCulture);

    public static string ProductName(string ar, string? en) => UiLanguage.Pick(ar, en);
}
