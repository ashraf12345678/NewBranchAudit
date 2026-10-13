using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-10-12: Trello board («المهام») — UI-only shapes built by Services/TaskBoardService.

/// <summary>One entry of the board switcher. Phase 1: saved filters, not an entity —
/// "mine" · "sent" · "team" · "branch-{id}".</summary>
public class TaskBoardOption
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Icon { get; set; } = "kanban";
}

public class TaskBoardViewModel
{
    public string BoardKey { get; set; } = "mine";
    public string BoardName { get; set; } = string.Empty;
    public List<TaskBoardOption> Boards { get; set; } = new();

    /// <summary>The «مهامي» board: cards are the viewer's own copies and can be dragged.</summary>
    public bool IsMyBoard => BoardKey == "mine";

    /// <summary>The «المؤرشفة» filter: archived cards, read-only (+ «استرجاع» for the creator).</summary>
    public bool ShowArchived { get; set; }

    public List<TaskBoardColumn> Columns { get; set; } = new();

    /// <summary>2026-10-13: «مهامي» (not the archive): add / rename / move / delete your own columns.</summary>
    public bool CanManageColumns => IsMyBoard && !ShowArchived;
    public bool CanAddColumn => CanManageColumns && Columns.Count < ITaskColumnService.MaxColumns;

    public List<CardPerson> Members { get; set; } = new();
    public List<TaskLabelOption> Labels { get; set; } = new();

    /// <summary>«عندك كمان: …» — tickets / visits / exams of «مهامي» (zero parts hidden).</summary>
    public MyWorkCounts Others { get; set; } = new(0, 0, 0, 0);

    /// <summary>Department managers: «عيّن لـ» in the composer and the full «+ مهمة جديدة» form.</summary>
    public bool CanAssignOthers { get; set; }

    public List<AssigneeOption> Assignees { get; set; } = new();

    public int OpenCount => Columns.Where(c => c.Status != WorkTaskStatus.Done).Sum(c => c.Cards.Count);
    public int OverdueCount => Columns.Sum(c => c.Cards.Count(k => k.DueState == "overdue"));
}

public class TaskBoardColumn
{
    /// <summary>2026-10-13: the TaskColumn on «مهامي»; null on the other boards (one column per status there).</summary>
    public int? Id { get; set; }

    /// <summary>The column's DOM key: "c{Id}" on «مهامي», the status name elsewhere.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The status of the cards in this column (the column's kind on «مهامي»).</summary>
    public WorkTaskStatus Status { get; set; }
    public string Name { get; set; } = string.Empty;
    public string KindName { get; set; } = string.Empty;

    /// <summary>Another column of the same kind exists — the only way this one may be deleted.</summary>
    public bool CanDelete { get; set; }
    public List<TaskCardViewModel> Cards { get; set; } = new();
}

/// <summary>A card on the board — one task copy (the «مهامي» board) or one batch (other boards, placed by the
/// aggregate status; <see cref="Id"/> is then the batch's first copy, the one the details window opens).</summary>
public class TaskCardViewModel
{
    public int Id { get; set; }
    public Guid BatchId { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool HasDescription { get; set; }
    public string? DescriptionPreview { get; set; }
    public WorkTaskStatus Status { get; set; }
    public double Position { get; set; }
    public DateTime CreatedAt { get; set; }

    public DateOnly? DueDate { get; set; }

    /// <summary>"overdue" (danger), "soon" (today/tomorrow, warning), "done" (success ✓), "later" (plain) or null.</summary>
    public string? DueState { get; set; }
    public string? DueText { get; set; }

    public int ChecklistDone { get; set; }
    public int ChecklistTotal { get; set; }
    public int AttachmentCount { get; set; }
    public int CommentCount { get; set; }
    public int? CoverAttachmentId { get; set; }

    public List<CardLabel> Labels { get; set; } = new();
    public List<CardPerson> Assignees { get; set; } = new();

    /// <summary>Copies in the batch / done copies — «4 من 6 نفّذوا», shown to the creator of a multi-recipient batch.</summary>
    public int BatchTotal { get; set; } = 1;
    public int BatchDone { get; set; }

    public bool CanDrag { get; set; }

    /// <summary>The viewer created the batch: batch-level fields (title, due date, labels, cover, archive).</summary>
    public bool CanEdit { get; set; }

    /// <summary>The viewer is the copy's assignee: move it, tick its checklist.</summary>
    public bool IsAssignee { get; set; }

    public bool IsArchived { get; set; }
    public bool FromAudit { get; set; }
}

public class CardLabel
{
    public int? Id { get; set; }
    public string Text { get; set; } = string.Empty;

    /// <summary>One of TaskLabelColors.All.</summary>
    public string ColorKey { get; set; } = "navy";

    /// <summary>Derived label («من تدقيق», branch, «للفريق كله», «عاجل»): a pill with text. User labels: an 8px bar.</summary>
    public bool IsSystem { get; set; }
}

public class CardPerson
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Initials { get; set; } = string.Empty;
}

public class TaskLabelOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorKey { get; set; } = "navy";
}

public class TaskChecklistItemViewModel
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsDone { get; set; }
    public CardPerson? Assignee { get; set; }

    /// <summary>Rename/remove: the creator of the batch, or whoever added the item.</summary>
    public bool CanEdit { get; set; }
}

public class TaskAttachmentViewModel
{
    public int Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public bool IsImage { get; set; }

    /// <summary>"PDF" / "DOCX" / "XLSX" / "HEIC"… for file tiles.</summary>
    public string Kind { get; set; } = string.Empty;
    public string SizeText { get; set; } = string.Empty;
    public int? CommentId { get; set; }
    public bool CanRemove { get; set; }
}
