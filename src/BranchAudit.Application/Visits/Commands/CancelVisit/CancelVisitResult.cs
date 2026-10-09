namespace BranchAudit.Application.Visits.Commands.CancelVisit;

public class CancelVisitResult
{
    /// <summary>How many visits were cancelled (1, or more for "this and all following").</summary>
    public int CancelledCount { get; set; }
}
