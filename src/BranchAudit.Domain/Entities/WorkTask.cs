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
}
