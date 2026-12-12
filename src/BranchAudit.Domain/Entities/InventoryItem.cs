using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-11-22: Inventory — a section of the item catalog (DESSERT, BAKERY, COLD DRINKS, …), editable (name, order).
/// <see cref="SourceKey"/> = the normalized section header of the branch inventory sheet it was imported from, so a
/// re-import finds the same section even after its Arabic name was edited. Null for sections created by hand.
/// </summary>
public class ItemSection : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string? SourceKey { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<InventoryItem> Items { get; set; } = new List<InventoryItem>();
}

/// <summary>
/// 2026-11-22: Inventory — one catalog item (source of truth: the branch inventory sheet, sheet «01»).
/// Stock quantities are counted in the item's UOM unit AS WRITTEN in the sheet (one box / one gallon / one bag / one pcs).
/// <see cref="UomText"/> is kept verbatim (only «Pcs» → «pcs»); PackLabel / PackSize / BaseUnit are filled only when
/// Application/Inventory/UomParser can read them unambiguously (else null) and are meant for later recipe conversion only.
/// Soft delete (IsActive) — old requests and movements must still resolve the row.
/// </summary>
public class InventoryItem : BaseEntity
{
    /// <summary>ERP code from the sheet; unique when present (31 sheet items have none).</summary>
    public string? ErpCode { get; set; }

    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }

    /// <summary>The sheet text this item was last imported with — a re-import renames the item only while
    /// <see cref="Name"/> still equals it (a name edited on screen is never overwritten).</summary>
    public string? ImportedName { get; set; }

    public int SectionId { get; set; }
    public ItemSection Section { get; set; } = null!;

    public ItemCategory Category { get; set; } = ItemCategory.Food;

    public string UomText { get; set; } = string.Empty;
    /// <summary>e.g. «box», «gal», «bag» (from «1box*1000»); null when not parsed.</summary>
    public string? PackLabel { get; set; }
    /// <summary>How many BaseUnits are in one pack (1000, 1.5, …); null when not parsed.</summary>
    public decimal? PackSize { get; set; }
    /// <summary>Normalized unit (pcs, g, kg, ml, L, pkt, roll, sheet); null when not parsed.</summary>
    public string? BaseUnit { get; set; }

    /// <summary>Warehouse minimum (in the UOM unit). Below it = «تحت الحد».</summary>
    public decimal MinWarehouseQty { get; set; }

    /// <summary>2026-11-28: the default minimum at every branch (UOM unit; 0 = none). A branch can override it
    /// (BranchItemMinimum). Below it = «تحت الحد» on «طلب بضاعة» and the BranchHome card.</summary>
    public decimal DefaultBranchMinQty { get; set; }

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    // 2026-11-28 (menu & recipes, phase 3): the unit bridge stock unit → recipe unit (e.g. «كيس 1 كجم» → 1000 «g»).
    // Both filled = a CONFIRMED bridge (only such items may be used in a recipe). Never filled silently from UomParser —
    // the item page only suggests. Cost per recipe unit is DERIVED (Application/Menu/RecipeCosting), never stored.

    /// <summary>Recipe unit code (g, ml, pcs, …); null = no bridge yet.</summary>
    public string? RecipeUnit { get; set; }
    /// <summary>How many recipe units are in ONE stock (UOM) unit; null = no bridge yet.</summary>
    public decimal? RecipeUnitsPerStockUnit { get; set; }
    /// <summary>Cost of ONE stock (UOM) unit in the company currency, entered by hand (no purchasing yet); null = unknown.</summary>
    public decimal? CostPerStockUnit { get; set; }
    /// <summary>When <see cref="CostPerStockUnit"/> last changed (UTC); history in ItemCostHistory.</summary>
    public DateTime? CostChangedAt { get; set; }
}
