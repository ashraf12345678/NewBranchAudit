using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Models;

/// <summary>
/// One row of the unified "مهامي" inbox (2026-09-26) — a pending WorkTask, an active ticket the
/// user is the Handler of, or an upcoming visit assigned to them. UI-only shape built by
/// MyWorkService; the page is a live query, not stored anywhere.
/// </summary>
public class MyWorkItemViewModel
{
    public NotificationEntityType Type { get; set; }
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>Short context line (branch, status, …).</summary>
    public string? Meta { get; set; }

    /// <summary>Task due date / ticket due date / visit date — null when the item has none.</summary>
    public DateOnly? DueDate { get; set; }

    public DateTime CreatedAt { get; set; }
    public bool IsOverdue { get; set; }
    public bool IsToday { get; set; }

    /// <summary>Link to the item's existing page (set by the controller via EntityLinks).</summary>
    public string Url { get; set; } = string.Empty;

    // 2026-10-02: extra context for the Branch Manager home page («مطلوب منك النهارده»), which is
    // built from these same items. Ticket-only fields are null for tasks/visits and vice versa.
    public TicketStatus? TicketStatus { get; set; }
    public SeverityLevel? Severity { get; set; }
    public int? BranchId { get; set; }
    public int? AssignedToDepartmentId { get; set; }
    public string? DepartmentName { get; set; }

    /// <summary>Reopened ticket: the QualityManager's rejection note (latest Reopened status log).</summary>
    public string? ReopenReason { get; set; }

    /// <summary>Task: the manager who sent it.</summary>
    public string? SenderName { get; set; }

    /// <summary>2026-10-02: exam assignment with an attempt running («كمّل الامتحان» instead of «ابدأ»).</summary>
    public bool AssessmentInProgress { get; set; }

    /// <summary>2026-10-12 (list view): task only — Pending / InProgress (the list groups tasks by it), auto-created
    /// from an audit answer, and whether its batch has attachments.</summary>
    public WorkTaskStatus? TaskStatus { get; set; }
    public bool FromAudit { get; set; }
    public bool HasAttachments { get; set; }

    public string TypeLabel => Type switch
    {
        NotificationEntityType.Task => UiText.T("مهمة"),
        NotificationEntityType.Ticket => UiText.T("تذكرة"),
        NotificationEntityType.AssessmentAssignment => UiText.T("امتحان"),
        _ => UiText.T("زيارة")
    };

    public string TypeIcon => Type switch
    {
        NotificationEntityType.Task => "clipboard-check",
        NotificationEntityType.Ticket => "alert-triangle",
        NotificationEntityType.AssessmentAssignment => "graduation-cap",
        _ => "calendar-clock"
    };
}

public class MyWorkViewModel
{
    public List<MyWorkItemViewModel> Items { get; set; } = new();

    /// <summary>2026-10-13: the open tasks grouped by the viewer's own «مهامي» columns (board order; kind = the dot).
    /// Null = the old grouping by status.</summary>
    public List<MyWorkTaskGroup>? TaskGroups { get; set; }

    /// <summary>True for department managers (ManagedDepartmentId != null) — shows "مهمة جديدة"
    /// and the "المهام المرسلة" tab.</summary>
    public bool CanCreateTasks { get; set; }

    /// <summary>Department managers, or anyone who has sent tasks before.</summary>
    public bool ShowSentTab { get; set; }

    public int TaskCount => Items.Count(i => i.Type == NotificationEntityType.Task);
    public int TicketCount => Items.Count(i => i.Type == NotificationEntityType.Ticket);
    public int VisitCount => Items.Count(i => i.Type == NotificationEntityType.Visit);
    public int AssessmentCount => Items.Count(i => i.Type == NotificationEntityType.AssessmentAssignment);
}

public class AssigneeOption
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
}

/// <summary>A branch in the "فرع معين" picker, with the manager the task would go to (null = no
/// manager → can't receive a task).</summary>
public class BranchTaskOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? ManagerName { get; set; }
}

public class TaskCreateViewModel
{
    public string DepartmentName { get; set; } = string.Empty;
    public List<AssigneeOption> Assignees { get; set; } = new();
    public List<BranchTaskOption> Branches { get; set; } = new();

    /// <summary>Recipients of a "whole team" task (department members minus the manager).</summary>
    public int TeamMemberCount { get; set; }

    public int BranchesWithManagerCount => Branches.Count(b => b.ManagerName is not null);

    public WorkTaskTarget Target { get; set; } = WorkTaskTarget.Person;
    public int? BranchId { get; set; }

    // posted-back values, so a validation error doesn't wipe the form
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? AssigneeId { get; set; }

    /// <summary>2026-10-12: «شخص» with several people selected (posted back after a validation error).</summary>
    public List<string> AssigneeIds { get; set; } = new();
    public DateOnly? DueDate { get; set; }

    /// <summary>2026-10-12: «عاجلة» (WorkTaskPriority.Urgent → the «عاجل» label on the card).</summary>
    public bool Urgent { get; set; }

    public List<string> ErrorMessages { get; set; } = new();
}

public class TaskDetailsViewModel
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string AssignedToName { get; set; } = string.Empty;
    public string CreatedByName { get; set; } = string.Empty;
    public DateOnly? DueDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public bool IsDone { get; set; }
    public bool IsOverdue { get; set; }

    /// <summary>Only the assignee may mark it done.</summary>
    public bool CanComplete { get; set; }

    public string TargetLabel { get; set; } = string.Empty;
    public string? BranchName { get; set; }

    /// <summary>Opened by the manager who sent it (not the assignee) — breadcrumb goes back to "المهام المرسلة".</summary>
    public bool ViewerIsCreator { get; set; }

    /// <summary>Every copy sent by the same submission — shown only to the creator of a
    /// multi-recipient task (team / branches), so they can follow progress.</summary>
    public List<TaskRecipientRow> BatchRecipients { get; set; } = new();
    public int BatchDoneCount => BatchRecipients.Count(r => r.IsDone);

    /// <summary>The task's shared conversation (2026-09-26) — every participant (creator + all
    /// recipients of the batch) sees the same thread, oldest first.</summary>
    public List<TaskCommentViewModel> Comments { get; set; } = new();

    /// <summary>Creator + distinct recipients — shown as "N مشارك في المحادثة".</summary>
    public int ParticipantCount { get; set; }

    // ---- 2026-10-12: card details window (Trello board) ----
    public Guid BatchId { get; set; }
    public WorkTaskStatus Status { get; set; }
    public string StatusName { get; set; } = string.Empty;

    /// <summary>2026-10-13: the assignee's own «مهامي» columns (key "c{id}", name) for the column picker, and the one this
    /// copy is in. Empty for everyone else (they see <see cref="StatusName"/>).</summary>
    public List<KeyValuePair<string, string>> Columns { get; set; } = new();
    public string? ColumnKey { get; set; }
    public WorkTaskPriority Priority { get; set; }
    public bool IsArchived { get; set; }
    public string BoardName { get; set; } = string.Empty;

    /// <summary>«من تدقيق 9 أكتوبر» → the audit (SourceAuditAnswerId set).</summary>
    public int? SourceAuditId { get; set; }
    public string? SourceAuditText { get; set; }

    public int? CoverAttachmentId { get; set; }
    public List<CardLabel> Labels { get; set; } = new();
    public List<CardPerson> Assignees { get; set; } = new();
    public List<TaskChecklistItemViewModel> Checklist { get; set; } = new();
    public List<TaskAttachmentViewModel> Attachments { get; set; } = new();
    public string? DueText { get; set; }

    /// <summary>The viewer created the batch (edits title, description, due date, labels, cover, archive).</summary>
    public bool CanEditBatch { get; set; }

    /// <summary>The viewer is this copy's assignee (moves it, «تم التنفيذ» / «إعادة فتح»).</summary>
    public bool CanMove { get; set; }

    /// <summary>Creator or recipient: comments, checklist ticks/items, uploads. False = read-only viewer (a manager
    /// above the assignee, or the manager of the assignee's department).</summary>
    public bool IsParticipant { get; set; }

    /// <summary>«تغيير المسؤول»: the creator of a single-copy batch who may send tasks to others.</summary>
    public bool CanChangeAssignee { get; set; }

    /// <summary>Rendered as the full page (Tasks/Details) rather than inside the board's modal.</summary>
    public bool IsFullPage { get; set; }

    /// <summary>The viewer created the batch (archive / restore — also while archived, when CanEditBatch is false).</summary>
    public bool IsCreator { get; set; }

    /// <summary>The viewer's initials (comment composer avatar).</summary>
    public string ViewerInitials { get; set; } = string.Empty;
}

public class TaskCommentViewModel
{
    public int Id { get; set; }
    public string AuthorUserId { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;

    /// <summary>Context next to the name: "منشئ المهمة", or the author's branch for a branch copy.</summary>
    public string? AuthorTag { get; set; }

    public string Body { get; set; } = string.Empty;
    public bool IsMine { get; set; }
    public bool IsSystem { get; set; }
    public string TimeAgo { get; set; } = string.Empty;
    public string CreatedAtText { get; set; } = string.Empty;

    /// <summary>2026-10-12: images/files sent with the comment (TaskAttachment.CommentId).</summary>
    public List<TaskAttachmentViewModel> Attachments { get; set; } = new();
}

/// <summary>
/// One task the user sent (2026-09-26, "المهام المرسلة"): all copies of one submission grouped
/// (WorkTask.BatchId), with how many recipients have done it. Opening it goes to the first copy's
/// Details, where the creator sees the full per-recipient list.
/// </summary>
public class SentTaskRow
{
    public int FirstTaskId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string TargetLabel { get; set; } = string.Empty;

    /// <summary>Assignee (and branch) for a single-recipient task; "N مستلم" otherwise.</summary>
    public string RecipientSummary { get; set; } = string.Empty;

    public DateOnly? DueDate { get; set; }
    public DateTime CreatedAt { get; set; }
    public int Total { get; set; }
    public int Done { get; set; }
    public bool IsOverdue { get; set; }

    /// <summary>Comments in the task's shared conversation (system entries excluded).</summary>
    public int CommentCount { get; set; }

    public bool IsComplete => Done == Total;
    public int Percent => Total == 0 ? 0 : (int)Math.Round(100.0 * Done / Total);
}

public class SentTasksViewModel
{
    public List<SentTaskRow> Rows { get; set; } = new();
    public bool CanCreateTasks { get; set; }
}

public class TaskRecipientRow
{
    public int TaskId { get; set; }
    public string AssigneeName { get; set; } = string.Empty;
    public string? BranchName { get; set; }
    public bool IsDone { get; set; }
    public DateTime? CompletedAt { get; set; }
}

/// <summary>Header bell (NotificationBellViewComponent).</summary>
public class NotificationBellViewModel
{
    public int UnreadCount { get; set; }
    public List<NotificationItemViewModel> Items { get; set; } = new();
}

public class NotificationItemViewModel
{
    public int Id { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public string TimeAgo { get; set; } = string.Empty;
    public string Icon { get; set; } = "bell";
}

/// <summary>2026-10-13: one «مهامي» column in the «قائمة» view.</summary>
public sealed record MyWorkTaskGroup(string Title, WorkTaskStatus Kind, List<MyWorkItemViewModel> Items);
