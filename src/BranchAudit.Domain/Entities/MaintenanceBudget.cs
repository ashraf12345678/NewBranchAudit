using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 4): the total maintenance budget of one calendar month (business-local), set by the
/// OperationsManager. One row per (Year, Month) — unique. Future and current months are editable; a month that is
/// over is read-only. Company-wide only (no per-branch budgets yet — see the plan file).
/// CreatedBy/UpdatedBy (BaseEntity) = who set/changed it; every change is also in MaintenanceSettingsChangeLog.
/// </summary>
public class MaintenanceBudget : BaseEntity
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Amount { get; set; }
}
