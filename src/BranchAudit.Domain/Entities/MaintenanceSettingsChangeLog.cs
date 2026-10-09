namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 4): append-only record of every maintenance-settings or budget change —
/// who, when, which field, old → new (as text, e.g. "SlaHoursUrgent" "24" → "12", "Budget 2026-11" "" → "50000").
/// </summary>
public class MaintenanceSettingsChangeLog
{
    public int Id { get; set; }
    public string Field { get; set; } = string.Empty;
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string ChangedById { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
}
