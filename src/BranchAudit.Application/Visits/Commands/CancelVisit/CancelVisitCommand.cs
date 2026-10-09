using MediatR;

namespace BranchAudit.Application.Visits.Commands.CancelVisit;

public enum CancelVisitScope
{
    /// <summary>Only this visit (the only option for a one-time visit).</summary>
    ThisOnly = 0,

    /// <summary>This visit + every later not-completed occurrence of its recurrence group, and the
    /// series is stopped so the recurrence top-up never extends it again.</summary>
    ThisAndFollowing = 1
}

/// <summary>2026-10-01: "حذف" a visit on the admin Visits page = soft cancel. See the handler.</summary>
public class CancelVisitCommand : IRequest<CancelVisitResult>
{
    public int VisitId { get; set; }
    public CancelVisitScope Scope { get; set; } = CancelVisitScope.ThisOnly;
}
