namespace BranchAudit.Application.Common.Interfaces;

/// <summary>
/// 2026-10-10: lets SubmitAuditCommandHandler find "the branch manager" of a branch for the tasks an
/// AuditQuestion.IsTaskTrigger answer creates — through the one resolver (IHierarchyResolver.BranchActorsAsync
/// with ViewBranchHome), which lives in WebApi. Implemented in WebApi (BranchManagerLookup).
/// </summary>
public interface IBranchManagerLookup
{
    /// <summary>Ids of every active user acting as manager of <paramref name="branchId"/> (empty when none).</summary>
    Task<List<string>> BranchManagerIdsAsync(int branchId);
}
