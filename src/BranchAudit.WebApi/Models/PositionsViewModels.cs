using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;

namespace BranchAudit.WebApi.Models;

// ---- 2026-10-09 (positions plan, phase 3): «الهيكل التنظيمي» (PositionsController.Hierarchy, design 03) and
// «مصفوفة الصلاحيات» (PermissionsController, design 02). SystemAdmin only. ----

public class HierarchyViewModel
{
    /// <summary>Active positions in tree order (depth = indentation).</summary>
    public List<HierarchyNode> Nodes { get; set; } = new();

    public int? SelectedId { get; set; }
    public string? SelectedName { get; set; }
    public int? SelectedParentId { get; set; }
    public string? SelectedParentName { get; set; }
    public bool SelectedIsSystemAdmin { get; set; }
    public List<HierarchyChild> Children { get; set; } = new();

    /// <summary>«يتبع» options — every active position except the selected one and its descendants (no cycles).</summary>
    public List<PositionOptionRow> ParentOptions { get; set; } = new();
}

public class HierarchyNode
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? DepartmentName { get; set; }
    public bool IsManager { get; set; }
    public int HolderCount { get; set; }
    public int Depth { get; set; }

    /// <summary>The CEO at the top (dark card in the design).</summary>
    public bool IsRootLike { get; set; }
    public bool IsVacant => HolderCount == 0;
}

public sealed record HierarchyChild(string Name, int HolderCount);

public class PermissionMatrixViewModel
{
    public List<MatrixColumn> Columns { get; set; } = new();

    /// <summary>Catalog rows grouped by area, in catalog order.</summary>
    public List<MatrixGroup> Groups { get; set; } = new();

    /// <summary>Cell value: (positionId, key) → scope.</summary>
    public Dictionary<(int PositionId, string Key), PermissionScope> Cells { get; set; } = new();

    /// <summary>Highlighted column (?positionId — the «N صلاحية» link on the departments page).</summary>
    public int? FocusPositionId { get; set; }
}

public class MatrixColumn
{
    public int PositionId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? DepartmentName { get; set; }
}

public class MatrixGroup
{
    public PermissionGroup Group { get; set; }
    public string Label { get; set; } = string.Empty;
    public List<MatrixRow> Rows { get; set; } = new();
}

public class MatrixRow
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;

    /// <summary>2026-10-12: Flag rows draw a round on/off toggle; Scope rows the scope chips.</summary>
    public PermissionKind Kind { get; set; }

    /// <summary>What the scope means for this key (localized).</summary>
    public string Hint { get; set; } = string.Empty;
}
