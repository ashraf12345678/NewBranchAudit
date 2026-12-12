using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Menu;
using BranchAudit.Domain.Entities;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-11-28: THE only writer of an item's unit bridge and cost (InventoryItem.RecipeUnit / RecipeUnitsPerStockUnit /
/// CostPerStockUnit / CostChangedAt) and of ItemCostHistory — used by the item page and the item import. Adds rows to the
/// context; the caller saves. Callers check MenuAccess.CanSeeCostsAsync first.
/// </summary>
public static class ItemCostService
{
    /// <summary>Sets the bridge (both or neither). Returns true when something changed.</summary>
    public static bool SetBridge(InventoryItem item, string? unit, decimal? unitsPerStockUnit)
    {
        if (item.RecipeUnit == unit && item.RecipeUnitsPerStockUnit == unitsPerStockUnit)
            return false;
        item.RecipeUnit = unit;
        item.RecipeUnitsPerStockUnit = unitsPerStockUnit;
        return true;
    }

    /// <summary>Sets the cost per stock unit and writes a history row when it changed. Returns true when it changed.</summary>
    public static bool SetCost(IApplicationDbContext context, InventoryItem item, decimal? cost, string userId, DateTime nowUtc)
    {
        if (item.CostPerStockUnit == cost)
            return false;
        context.ItemCostHistories.Add(new ItemCostHistory
        {
            Item = item, OldCost = item.CostPerStockUnit, NewCost = cost, ChangedAt = nowUtc, UserId = userId
        });
        item.CostPerStockUnit = cost;
        item.CostChangedAt = nowUtc;
        return true;
    }

    /// <summary>Validation of the three fields as typed (item page). Empty errors = valid.</summary>
    public static List<string> Validate(string? unit, decimal? perStock, decimal? cost)
    {
        var errors = new List<string>();
        var hasUnit = !string.IsNullOrEmpty(unit);
        if (hasUnit && !MenuRules.IsRecipeUnit(unit))
            errors.Add(Localization.UiText.T("وحدة الوصفة مش من القائمة."));
        if (hasUnit != perStock.HasValue)
            errors.Add(Localization.UiText.T("وحدة الوصفة وعددها في وحدة المخزن لازم يتكتبوا مع بعض، أو يتسابوا فاضيين."));
        if (perStock is decimal p && !MenuRules.IsValidUnitsPerStock(p))
            errors.Add(Localization.UiText.T("عدد وحدات الوصفة لازم يكون رقم أكبر من صفر (لحد 4 أرقام عشرية)."));
        if (cost is decimal c && !MenuRules.IsValidCost(c))
            errors.Add(Localization.UiText.T("التكلفة لازم تكون رقم موجب (لحد 4 أرقام عشرية)."));
        return errors;
    }
}
