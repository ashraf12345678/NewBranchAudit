using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): the single maintenance settings row (Id = 1, seeded by the
/// AddMaintenanceFoundation migration). SLA hours are calendar hours with no pause while waiting for
/// parts; a work order copies its hours/due time when it is created (and again only when its priority
/// changes), so editing these later never moves an existing work order's deadline.
/// Currency and VAT are read from here everywhere — never hard-coded in views.
/// </summary>
public class MaintenanceSettings : BaseEntity
{
    public int SlaHoursUrgent { get; set; } = 24;
    public int SlaHoursHigh { get; set; } = 48;
    public int SlaHoursNormal { get; set; } = 72;
    public int SlaHoursLow { get; set; } = 168;

    /// <summary>VAT rate in percent (15 = 15%). Applied to quotations from VAT-registered suppliers.</summary>
    public decimal VatRatePercent { get; set; } = 15m;

    /// <summary>
    /// 2026-10-06 (phase 4): optional target for the average repair time, in hours (creation → «إنهاء التنفيذ»).
    /// Null = no target (the home's «الهدف» line is hidden).
    /// </summary>
    public int? RepairTimeTargetHours { get; set; }

    /// <summary>
    /// 2026-10-06 (phase 5): optional target for SLA compliance, in percent (e.g. 90). Null = no target (the report's
    /// «الهدف» line is hidden).
    /// </summary>
    public int? SlaComplianceTargetPercent { get; set; }

    public string CurrencySymbolAr { get; set; } = "ر.س";
    public string CurrencyCodeEn { get; set; } = "SAR";

    public int SlaHoursFor(WorkOrderPriority priority) => priority switch
    {
        WorkOrderPriority.Urgent => SlaHoursUrgent,
        WorkOrderPriority.High => SlaHoursHigh,
        WorkOrderPriority.Low => SlaHoursLow,
        _ => SlaHoursNormal
    };
}
