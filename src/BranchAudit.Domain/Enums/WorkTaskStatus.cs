namespace BranchAudit.Domain.Enums;

/// <summary>
/// Status of a WorkTask (2026-09-26). Pending must stay the zero value: the column is stored as a
/// string with a database default, and EF Core treats the CLR default as "not set" (same caveat
/// as AttachmentPurpose / QuestionType).
/// </summary>
public enum WorkTaskStatus
{
    Pending = 0,
    Done = 1
}
