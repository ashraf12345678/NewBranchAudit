namespace BranchAudit.Domain.Enums;

/// <summary>
/// 2026-09-15: added Resolved/Reopened for the resolve → validate workflow (see
/// Authorization/Policies.cs: ResolveTickets/ValidateTickets, and TicketsController.
/// Resolve/Approve/Reopen). Closed is now reached only through QualityManager's Approve
/// action, never directly by a BranchManager.
/// </summary>
public enum TicketStatus
{
    Open = 1,
    InProgress = 2,
    Closed = 3,
    Rejected = 4,

    /// <summary>Handler (BranchManager) marked it resolved — awaiting Validator (QualityManager) review.</summary>
    Resolved = 5,

    /// <summary>Validator rejected the resolution; back with the Handler to try again.</summary>
    Reopened = 6
}
