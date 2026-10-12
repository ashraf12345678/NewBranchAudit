namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-10 (positions plan, phase 4): "a branch this user is responsible for" — the «فروعه» (Branches) scope.
/// Several rows per user (e.g. an area manager). ApplicationUser.ManagedBranchId stays THE branch manager (one per
/// branch: ticket handler, stage-7 confirmation, branch home); a user's «فروعه» branches = these rows ∪ that one.
/// UserId is an AspNetUsers id (Identity lives in Infrastructure — no navigation, like Visit.SupervisorId).
/// </summary>
public class UserBranch
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
}
