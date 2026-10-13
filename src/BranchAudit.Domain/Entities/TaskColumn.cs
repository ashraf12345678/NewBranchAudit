using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// One column of a user's own «مهامي» board (2026-10-13, Trello board phase 2a). Every user has their own columns —
/// they place their OWN task copies (WorkTask.AssignedToUserId == UserId), so nobody else is affected.
/// <see cref="Kind"/> ties the column to a WorkTaskStatus: a card in the column has that status, so completion,
/// notifications, «مفتوحة» counts, escalation and every other status rule keep working unchanged.
/// The three defaults are created lazily (ITaskColumnService.EnsureColumnsAsync) with Name = null (= the localized
/// default name of the kind). At least one active column of every kind always exists. Soft delete only (IsActive).
/// </summary>
public class TaskColumn : BaseEntity
{
    /// <summary>Owner (FK to AspNetUsers).</summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>Null = the default name of <see cref="Kind"/> («جديدة» / «قيد التنفيذ» / «تمت», follows the UI language).</summary>
    public string? Name { get; set; }

    /// <summary>The status a card in this column has. Fixed after creation.</summary>
    public WorkTaskStatus Kind { get; set; } = WorkTaskStatus.Pending;

    /// <summary>Order on the board (1000, 2000…; midpoint on a move, renumbered when tight).</summary>
    public double Position { get; set; }

    public bool IsActive { get; set; } = true;
}
