using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-13: Coffee Calibration — one shift's calibration at one branch (unique per branch + business date
/// + shift). One session holds one entry per calibrated bean/recipe. CreatedBy (BaseEntity) = the branch
/// manager's user id. Editable only on its own BusinessDate (AppClock.Today); past days are locked server-side.
/// </summary>
public class CalibrationSession : BaseEntity
{
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    public DateOnly BusinessDate { get; set; }
    public CalibrationShift Shift { get; set; } = CalibrationShift.Morning;

    /// <summary>Baristas are not app users — free text.</summary>
    public string BaristaName { get; set; } = string.Empty;

    /// <summary>WATER total dissolved solids (ppm), measured once per session — «أملاح المية (PPM)».
    /// Not beverage TDS (no refractometer in branches).</summary>
    public decimal WaterTdsPpm { get; set; }

    public ICollection<CalibrationEntry> Entries { get; set; } = new List<CalibrationEntry>();
}
