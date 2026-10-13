using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// A simple business task a department manager assigns to a member of their own department
/// (2026-09-26). Not a Ticket: no branch, no evidence, no validation step — the assignee just
/// marks it Done. Named WorkTask (table "WorkTasks") because "Task" would collide with
/// System.Threading.Tasks.Task everywhere in this codebase.
///
/// Who may create one (manager's ManagedDepartmentId == assignee's DepartmentId) is enforced in
/// WebApi.Controllers.TasksController, not here.
/// </summary>
public class WorkTask : BaseEntity
{
    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>Identity user id of the assignee (FK to AspNetUsers, configured in Infrastructure).</summary>
    public string AssignedToUserId { get; set; } = string.Empty;

    /// <summary>Identity user id of the department manager who created it (FK to AspNetUsers).</summary>
    public string CreatedByUserId { get; set; } = string.Empty;

    /// <summary>Optional plain calendar deadline (business-local date, compare with AppClock.Today).</summary>
    public DateOnly? DueDate { get; set; }

    public WorkTaskStatus Status { get; set; } = WorkTaskStatus.Pending;

    /// <summary>UTC time the assignee marked it Done; null while Pending.</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>What the manager picked when creating it (person / whole team / all branches / one
    /// branch) — see WorkTaskTarget. Added 2026-09-26.</summary>
    public WorkTaskTarget Target { get; set; } = WorkTaskTarget.Person;

    /// <summary>For branch-targeted copies (AllBranches / Branch): the branch this copy is for; its
    /// assignee is that branch's manager. Null for Person / Team.</summary>
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }

    /// <summary>Shared by every copy created by the same "new task" submission, so the creator can
    /// see progress across all recipients (X of N done).</summary>
    public Guid? BatchId { get; set; }

    /// <summary>2026-10-10: set when the task was created automatically from a «غير مطابق» answer to an
    /// AuditQuestion with IsTaskTrigger (assignee = the branch manager). Null for manual tasks.</summary>
    public int? SourceAuditAnswerId { get; set; }
    public AuditAnswer? SourceAuditAnswer { get; set; }

    // ---- 2026-10-12: Trello board («المهام») ----

    /// <summary>Order of this copy inside its column (the assignee's cards of the same Status). Midpoint of the
    /// neighbours on a move; the column is renumbered 1000, 2000… when a gap gets under 0.001.</summary>
    public double Position { get; set; }

    public WorkTaskPriority Priority { get; set; } = WorkTaskPriority.Normal;

    /// <summary>Soft "delete": archived copies leave the board and «مهامي» (the «المؤرشفة» filter shows them).
    /// Never hard-deleted.</summary>
    public bool IsArchived { get; set; }

    /// <summary>The TaskAttachment chosen as the card cover (batch-level, same on every copy). Null = the first
    /// image attachment, if any. Not a FK: attachments are keyed by BatchId, not by copy.</summary>
    public int? CoverAttachmentId { get; set; }

    /// <summary>2026-10-13: the assignee's own «مهامي» column (TaskColumn of the assignee). Null, inactive or of another
    /// kind than <see cref="Status"/> = the assignee's first column of that status (ITaskColumnService.Resolve) — so a
    /// status change made anywhere else (Complete, audits, the details window) still lands in a sensible column.</summary>
    public int? ColumnId { get; set; }

    /// <summary>Checklist items of THIS copy (items are per copy; the creator's items are added to every copy).</summary>
    public List<TaskChecklistItem> ChecklistItems { get; set; } = new();
}
