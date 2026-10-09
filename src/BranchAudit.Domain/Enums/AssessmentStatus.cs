namespace BranchAudit.Domain.Enums;

/// <summary>2026-10-02: exam lifecycle. Archived is the exam's soft delete (an exam is never hard-deleted);
/// only Published exams can be assigned.</summary>
public enum AssessmentStatus
{
    Draft = 0,
    Published = 1,
    Archived = 2
}
