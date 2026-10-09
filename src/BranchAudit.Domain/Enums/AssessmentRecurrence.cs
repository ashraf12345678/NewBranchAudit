namespace BranchAudit.Domain.Enums;

/// <summary>2026-10-02: how often an assignment repeats. The next one is created lazily (no background
/// job) — see WebApi Services/AssessmentAssignmentService.TopUpAsync.</summary>
public enum AssessmentRecurrence
{
    None = 0,
    Monthly = 1,
    Quarterly = 2,
    SemiAnnual = 3,
    Annual = 4
}
