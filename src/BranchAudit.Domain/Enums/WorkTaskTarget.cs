namespace BranchAudit.Domain.Enums;

/// <summary>
/// Who a task was sent to when it was created (2026-09-26). A multi-recipient target is stored as
/// one WorkTask copy per recipient, all sharing WorkTask.BatchId — each person completes their own.
/// Person must stay the zero value (string column with a database default — same caveat as
/// WorkTaskStatus / QuestionType).
/// </summary>
public enum WorkTaskTarget
{
    /// <summary>One member of the manager's own department.</summary>
    Person = 0,

    /// <summary>Every active member of the manager's department (one copy each, manager excluded).</summary>
    Team = 1,

    /// <summary>The manager of every active branch that has one (one copy per branch).</summary>
    AllBranches = 2,

    /// <summary>The manager of one chosen branch.</summary>
    Branch = 3
}
