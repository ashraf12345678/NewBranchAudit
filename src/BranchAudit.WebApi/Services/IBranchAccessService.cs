namespace BranchAudit.WebApi.Services;

/// <summary>
/// Data Scope: answers "which branch data can the current user see", kept deliberately
/// separate from Authorization ("which actions can the current user perform" — see
/// Authorization/Policies.cs). Before this refactor each role controller re-implemented
/// its own scoping inline (BranchManagerController.GetManagedBranchIdAsync,
/// SupervisorController's ad hoc SupervisorBranches query, QualityManagerController simply
/// never filtering) — this is the single place that logic now lives, shared by the
/// resource-oriented controllers (TicketsController, VisitsController, ...).
///
/// Scoping rules:
///   - Supervisor     -> the branches linked to them via SupervisorBranch (many)
///   - BranchManager   -> exactly one branch, ApplicationUser.ManagedBranchId
///   - QualityManager -> unrestricted (every branch)
///
/// This only governs *branch-scoped resources* (tickets, branch listings, ...). It does not
/// cover ownership-style checks that aren't about branch membership — e.g. "a Supervisor may
/// only view their own submitted visit reports" stays an explicit check in VisitsController,
/// since two different supervisors can be assigned to the same branch.
/// </summary>
public interface IBranchAccessService
{
    /// <summary>True for roles with no branch restriction (QualityManager).</summary>
    Task<bool> HasFullBranchAccessAsync();

    /// <summary>
    /// The set of branch ids the current user may see/act on, or null when access is
    /// unrestricted (see <see cref="HasFullBranchAccessAsync"/>). Never null for
    /// Supervisor/BranchManager — an empty set means "no branches assigned yet", not
    /// "no restriction".
    /// </summary>
    Task<HashSet<int>?> GetAccessibleBranchIdsAsync();

    /// <summary>Convenience check: does the current user's scope include this branch?</summary>
    Task<bool> CanAccessBranchAsync(int branchId);
}
