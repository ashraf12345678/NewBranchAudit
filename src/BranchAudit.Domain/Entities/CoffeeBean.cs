using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-13: Coffee Calibration — a coffee bean (كولومبي، بليند، …). Soft delete via IsActive (old
/// calibration entries must still resolve their bean through the recipe).
/// </summary>
public class CoffeeBean : BaseEntity
{
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}
