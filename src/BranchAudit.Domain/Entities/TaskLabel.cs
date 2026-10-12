using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// A user label for tasks (2026-10-12, Trello board). Picked/created inline in the labels popover.
/// DepartmentId null = offered to everyone; otherwise to that department's members and manager.
/// Soft delete only (IsActive). Derived labels («من تدقيق», branch name, «للفريق كله», «عاجل») are NOT stored.
/// </summary>
public class TaskLabel : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }

    /// <summary>One of <see cref="TaskLabelColors.All"/>.</summary>
    public string ColorKey { get; set; } = TaskLabelColors.Navy;

    public int? DepartmentId { get; set; }
    public string CreatedByUserId { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

