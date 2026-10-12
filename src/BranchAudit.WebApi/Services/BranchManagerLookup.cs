using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Authorization;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-10: the Application-layer face of <see cref="IHierarchyResolver.BranchActorsAsync"/> for "the branch
/// manager" (ViewBranchHome holders whose «فروعه» cover the branch) — used for the tasks that audit answers to
/// AuditQuestion.IsTaskTrigger questions create.
/// </summary>
public class BranchManagerLookup : IBranchManagerLookup
{
    private readonly IHierarchyResolver _hierarchy;

    public BranchManagerLookup(IHierarchyResolver hierarchy) => _hierarchy = hierarchy;

    public async Task<List<string>> BranchManagerIdsAsync(int branchId) =>
        (await _hierarchy.BranchActorsAsync(branchId, Policies.ViewBranchHome)).Select(u => u.Id).Distinct().ToList();
}
