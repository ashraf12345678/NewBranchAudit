using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// A comment in a task's shared conversation (2026-09-26). One conversation per task submission,
/// keyed by WorkTask.BatchId — so a task sent to the whole team / all branches has ONE thread that
/// the creator and every recipient can read and write (decided by the user: shared, not a private
/// thread per copy). Who may read/write is enforced in TasksController, not here.
///
/// IsSystem marks automatic entries (e.g. "✓ نفذ المهمة" when someone completes their copy);
/// they are shown differently and never trigger notifications.
/// </summary>
public class TaskComment : BaseEntity
{
    /// <summary>The conversation this comment belongs to (= WorkTask.BatchId of the task).</summary>
    public Guid BatchId { get; set; }

    /// <summary>Identity user id of the author (FK to AspNetUsers, configured in Infrastructure).</summary>
    public string AuthorUserId { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public bool IsSystem { get; set; }
}
