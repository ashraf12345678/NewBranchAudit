using System.Globalization;
using System.Security.Claims;
using BranchAudit.Application.Menu;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Authorization;

namespace BranchAudit.WebApi.Services;

/// <summary>2026-11-28: labels and number formats of the menu pages (one place).</summary>
public static class MenuText
{
    public static string ProductName(Product p) => UiLanguage.Pick(p.Name, p.NameEn);
    public static string CategoryName(ProductCategory c) => UiLanguage.Pick(c.Name, c.NameEn);
    public static string SizeName(ProductSize s) => UiLanguage.Pick(s.Name, s.NameEn);

    /// <summary>«جم» / "g" — the label of a recipe-unit code (the code itself when unknown).</summary>
    public static string Unit(string? code)
    {
        if (string.IsNullOrEmpty(code)) return "—";
        foreach (var (c, ar) in MenuRules.RecipeUnits)
            if (c == code) return UiText.T(ar);
        return code;
    }

    /// <summary>«14.00» — prices / costs, always two decimals, Latin digits.</summary>
    public static string Amount(decimal? v) => v is decimal d ? MoneyText.Amount(decimal.Round(d, 2, MidpointRounding.AwayFromZero)) : "—";

    /// <summary>«0.140» — a cost per recipe unit (up to 4 decimals, at least 3).</summary>
    public static string UnitCost(decimal? v) => v is decimal d ? d.ToString("0.000#", CultureInfo.InvariantCulture) : "—";

    /// <summary>«18» / «0.75» — a quantity or factor for display / an input (up to 4 decimals).</summary>
    public static string Qty(decimal? v) => v is decimal d ? d.ToString("0.####", CultureInfo.InvariantCulture) : string.Empty;

    public static string Factor(decimal f) => f.ToString("0.00#", CultureInfo.InvariantCulture);

    /// <summary>«36.2%».</summary>
    public static string Percent(decimal? v) => v is decimal d ? decimal.Round(d, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—";

    /// <summary>«+21.4%» / «-5.0%» — a deviation from the HQ price.</summary>
    public static string SignedPercent(decimal? v) => v is decimal d ? (d > 0 ? "+" : "") + Percent(d) : "—";

    /// <summary>Cost-of-price tone: ≤ target = good, > high = bad, between = warn, unknown = muted.</summary>
    public static string CostTone(decimal? costPercent, MenuOptions o) => costPercent switch
    {
        null => "muted",
        decimal p when p <= o.TargetCostPercent => "good",
        decimal p when p > o.HighCostPercent => "bad",
        _ => "warn"
    };
}

/// <summary>2026-11-28: who sees / edits costs — ONE rule: holders of ManageProducts OR ViewMenuCosts. On the item page the
/// unit bridge + cost fields additionally need the page's own key (ManageInventoryItems).</summary>
public static class MenuAccess
{
    public static async Task<bool> CanSeeCostsAsync(IAuthorizationService auth, ClaimsPrincipal user) =>
        (await auth.AuthorizeAsync(user, Policies.ViewMenuCosts)).Succeeded || (await auth.AuthorizeAsync(user, Policies.ManageProducts)).Succeeded;
}
