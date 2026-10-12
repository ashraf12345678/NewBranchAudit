namespace BranchAudit.Domain.Enums;

/// <summary>
/// Priority of a WorkTask (2026-10-12, Trello board). Urgent shows the «عاجل» danger label on the card.
/// Normal must stay the zero value: string column with a database default (same caveat as WorkTaskStatus).
/// </summary>
public enum WorkTaskPriority
{
    Normal = 0,
    Urgent = 1
}
