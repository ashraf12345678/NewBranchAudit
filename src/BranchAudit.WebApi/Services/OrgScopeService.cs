using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// One piece of work as the hierarchy sees it: its branch, the department it is routed to, and its owner (the
/// supervisor of a visit, the handler of a ticket, the assignee of a task, the requester of an approval).
/// </summary>
public sealed record OrgItem(int? BranchId, int? DepartmentId, string? OwnerUserId, int? OwnerDepartmentId = null);

/// <summary>
/// What one user's grant for one permission COVERS (positions plan, phases 4 + 6) — the single definition used by
/// visibility (as a query filter, <see cref="ToSpec"/>), escalation and approval routing:
///   «الكل» (All) = everything; «فروعه» (Branches) = items in their branches (UserBranch ∪ ManagedBranchId);
///   «قسمه» (Department) = items routed to their department or owned by someone in it; «خاص» (Own) = their own items.
/// Their own items are always covered.
/// </summary>
public sealed class Coverage
{
    public bool IsAll { get; init; }
    public HashSet<int> BranchIds { get; init; } = new();
    public int? DepartmentId { get; init; }
    public string UserId { get; init; } = string.Empty;

    /// <summary>Active members of <see cref="DepartmentId"/> (filled for a Department scope — the query side needs them).</summary>
    public HashSet<string> DepartmentMemberIds { get; init; } = new();

    public bool Covers(OrgItem item) =>
        IsAll
        || (item.BranchId is int b && BranchIds.Contains(b))
        || (DepartmentId is int d && (item.DepartmentId == d || item.OwnerDepartmentId == d
                                      || (item.OwnerUserId is not null && DepartmentMemberIds.Contains(item.OwnerUserId))))
        || (item.OwnerUserId is not null && item.OwnerUserId == UserId);

    public ScopeSpec ToSpec()
    {
        if (IsAll)
            return ScopeSpec.All;
        var users = new HashSet<string>(DepartmentMemberIds) { UserId };
        return new ScopeSpec { BranchIds = BranchIds, UserIds = users, DepartmentId = DepartmentId };
    }

    public static Coverage Nothing(string userId) => new() { UserId = userId };
}

/// <summary>
/// The query form of a <see cref="Coverage"/>: IsAll → everything; otherwise an item is visible when its branch is in
/// <see cref="BranchIds"/>, or its person (supervisor / creator / assignee) is in <see cref="UserIds"/>, or it is routed
/// to <see cref="DepartmentId"/>.
/// </summary>
public sealed class ScopeSpec
{
    public bool IsAll { get; init; }
    public HashSet<int> BranchIds { get; init; } = new();
    public HashSet<string> UserIds { get; init; } = new();
    public int? DepartmentId { get; init; }

    public static ScopeSpec All { get; } = new() { IsAll = true };

    public bool AllowsBranch(int branchId) => IsAll || BranchIds.Contains(branchId);
    public bool AllowsUser(string? userId) => IsAll || (userId is not null && UserIds.Contains(userId));
}

/// <summary>One position above someone, with the holders of it who cover the item.</summary>
public sealed record ResolvedStep(int PositionId, List<ApplicationUser> Holders);

/// <summary>
/// 2026-10-10 (positions plan, phases 4 + 6): THE hierarchy resolver — one implementation shared by visibility,
/// escalation and approval routing (never three copies).
///   • CoverageAsync / ScopeAsync — what a user's grant covers (visibility). A manager sees subordinates' work only
///     when it falls inside their own scope (the coverage rule) — the hierarchy itself never widens it.
///   • ResolveUpwardAsync(item, fromUser, key) — walks the positions above <c>fromUser</c>'s, nearest first. At each
///     one, only the holders who (a) hold <c>key</c> (when given) and (b) whose coverage covers the item count — e.g.
///     of three «مدير منطقة» holders, only those whose «فروعه» contain the item's branch. A position with no such
///     holder is skipped and the walk continues upward. Never "all holders" blindly.
///   • RouteApprovalAsync — the first resolved step (the nearest covering approver above the requester); if nobody
///     above covers it, the holders of the key anywhere whose coverage covers the item; else nobody.
/// Never used for managing accounts (decision 5).
/// </summary>
public interface IHierarchyResolver
{
    Task<Coverage> CoverageAsync(ApplicationUser user, string? permissionKey);
    Task<List<ResolvedStep>> ResolveUpwardAsync(OrgItem item, string fromUserId, string? permissionKey);
    Task<List<ApplicationUser>> RouteApprovalAsync(OrgItem item, string? requesterUserId, string approvingKey);

    /// <summary>
    /// 2026-10-10 (positions plan, phase 5): the BRANCH-ADDRESSED actors of a branch for one permission — every active
    /// user whose «فروعه» set (UserBranch ∪ ManagedBranchId) contains <paramref name="branchId"/> and whose position
    /// holds <paramref name="permissionKey"/>. Used by every "the branch manager" path (handler of a branch ticket,
    /// stage-7 confirmation, branch notifications). Several actors → the first one to act wins (claims in the actions).
    /// </summary>
    Task<List<ApplicationUser>> BranchActorsAsync(int branchId, string permissionKey);

    /// <summary>The branches <paramref name="user"/> acts for with <paramref name="permissionKey"/> (their «فروعه» set when
    /// they hold the key, else empty).</summary>
    Task<HashSet<int>> ActorBranchIdsAsync(ApplicationUser user, string permissionKey);

    /// <summary>Branches that have at least one actor for <paramref name="permissionKey"/> (the "nobody can act" warnings).</summary>
    Task<HashSet<int>> BranchesWithActorsAsync(string permissionKey);
}

/// <summary>Visibility side of the resolver for the signed-in user (the shared queries call this).</summary>
public interface IOrgScopeService
{
    Task<ScopeSpec> ScopeAsync(ClaimsPrincipal user, string permissionKey);

    /// <summary>The user's «فروعه» branches: UserBranch rows ∪ ManagedBranchId.</summary>
    Task<HashSet<int>> ResponsibleBranchIdsAsync(string userId);
}

public class OrgScopeService : IOrgScopeService, IHierarchyResolver
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPermissionService _permissions;
    private readonly IBranchAccessService _branchAccess;

    // Per request (scoped): the tree, and coverages already computed.
    private Dictionary<int, (int? Parent, int? DepartmentId)>? _positions;
    private readonly Dictionary<(string, string?), Coverage> _coverages = new();

    public OrgScopeService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IPermissionService permissions,
        IBranchAccessService branchAccess)
    {
        _context = context;
        _userManager = userManager;
        _permissions = permissions;
        _branchAccess = branchAccess;
    }

    private async Task<Dictionary<int, (int? Parent, int? DepartmentId)>> PositionsAsync() =>
        _positions ??= await _context.Positions.Where(p => p.IsActive)
            .ToDictionaryAsync(p => p.Id, p => (p.ReportsToPositionId, p.DepartmentId));

    // ---- visibility ----

    public async Task<ScopeSpec> ScopeAsync(ClaimsPrincipal principal, string permissionKey)
    {
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return new ScopeSpec();

        var positionId = await _permissions.GetPositionIdAsync(userId);
        if (positionId is null)
        {
            // Safety net (no position yet): the old branch rule + own items.
            var legacy = await _branchAccess.GetAccessibleBranchIdsAsync();
            return legacy is null ? ScopeSpec.All : new ScopeSpec { BranchIds = legacy, UserIds = new() { userId } };
        }

        var user = await _userManager.FindByIdAsync(userId);
        return user is null ? new ScopeSpec() : (await CoverageAsync(user, permissionKey)).ToSpec();
    }

    public Task<HashSet<int>> ResponsibleBranchIdsAsync(string userId) =>
        BranchAccessService.ResponsibleBranchIdsAsync(_context, _userManager, userId);

    // ---- coverage ----

    public async Task<Coverage> CoverageAsync(ApplicationUser user, string? permissionKey)
    {
        if (_coverages.TryGetValue((user.Id, permissionKey), out var cached))
            return cached;

        PermissionScope? scope;
        if (user.PositionId is not int positionId)
        {
            // No position: the safety-net role rule decides whether they hold the key at all; coverage = their own
            // linked branches (old behaviour) or everything for the old full-access roles.
            var legacyAll = await PermissionHolders.UserAsync(_context, _userManager, user, PermissionCatalog.ViewExecutiveDashboard);
            var coverage0 = legacyAll ? new Coverage { IsAll = true, UserId = user.Id }
                : new Coverage { BranchIds = await ResponsibleBranchIdsAsync(user.Id), UserId = user.Id };
            return _coverages[(user.Id, permissionKey)] = coverage0;
        }
        else
        {
            var grants = await _permissions.GetGrantsAsync(positionId);
            if (permissionKey is null)
            {
                var scopes = BranchAccessService.BranchDataKeys.Where(grants.ContainsKey).Select(k => grants[k]).ToList();
                scope = scopes.Count == 0 ? null : scopes.Max();
            }
            else
            {
                scope = grants.TryGetValue(permissionKey, out var s) ? s : null;
            }
        }

        Coverage coverage = scope switch
        {
            PermissionScope.All => new Coverage { IsAll = true, UserId = user.Id },
            PermissionScope.Branches => new Coverage { BranchIds = await ResponsibleBranchIdsAsync(user.Id), UserId = user.Id },
            PermissionScope.Department => await DepartmentCoverageAsync(user),
            PermissionScope.Own => new Coverage { UserId = user.Id },
            _ => Coverage.Nothing(user.Id)
        };
        return _coverages[(user.Id, permissionKey)] = coverage;
    }

    private async Task<Coverage> DepartmentCoverageAsync(ApplicationUser user)
    {
        var positions = await PositionsAsync();
        var departmentId = user.PositionId is int p && positions.TryGetValue(p, out var info) ? info.DepartmentId : user.DepartmentId;
        var members = departmentId is int d
            ? (await _userManager.Users.Where(u => u.IsActive && u.DepartmentId == d).Select(u => u.Id).ToListAsync()).ToHashSet()
            : new HashSet<string>();
        return new Coverage { DepartmentId = departmentId, DepartmentMemberIds = members, UserId = user.Id };
    }

    // ---- upward resolution ----

    public async Task<List<ResolvedStep>> ResolveUpwardAsync(OrgItem item, string fromUserId, string? permissionKey)
    {
        var from = await _userManager.FindByIdAsync(fromUserId);
        if (from?.PositionId is not int start)
            return new();

        var positions = await PositionsAsync();
        var chain = new List<int>();
        var seen = new HashSet<int> { start };
        var current = positions.TryGetValue(start, out var s0) ? s0.Parent : null;
        while (current is int c && seen.Add(c) && positions.ContainsKey(c))
        {
            chain.Add(c);
            current = positions[c].Parent;
        }
        if (chain.Count == 0)
            return new();

        var holders = await _userManager.Users
            .Where(u => u.IsActive && u.PositionId != null && chain.Contains(u.PositionId.Value))
            .ToListAsync();

        var steps = new List<ResolvedStep>();
        foreach (var positionId in chain)
        {
            if (permissionKey is not null && !(await _permissions.GetGrantsAsync(positionId)).ContainsKey(permissionKey))
                continue;
            var covering = new List<ApplicationUser>();
            foreach (var h in holders.Where(h => h.PositionId == positionId))
                if ((await CoverageAsync(h, permissionKey)).Covers(item))
                    covering.Add(h);
            if (covering.Count > 0)
                steps.Add(new ResolvedStep(positionId, covering));
        }
        return steps;
    }

    public async Task<List<ApplicationUser>> RouteApprovalAsync(OrgItem item, string? requesterUserId, string approvingKey)
    {
        if (requesterUserId is not null)
        {
            var steps = await ResolveUpwardAsync(item, requesterUserId, approvingKey);
            if (steps.Count > 0)
                return steps[0].Holders;
        }

        // Nobody above the requester covers it: the holders of the key anywhere who cover the item (never blindly all).
        var result = new List<ApplicationUser>();
        foreach (var u in (await _permissions.UsersHoldingAsync(approvingKey)).Where(u => u.IsActive && u.Id != requesterUserId))
            if ((await CoverageAsync(u, approvingKey)).Covers(item))
                result.Add(u);
        return result;
    }

    // ---- branch-addressed actors (phase 5) ----

    /// <summary>Active holders of the key with their «فروعه» set (UserBranch ∪ ManagedBranchId), once per request per key.</summary>
    private readonly Dictionary<string, List<(ApplicationUser User, HashSet<int> Branches)>> _branchActors = new();

    private async Task<List<(ApplicationUser User, HashSet<int> Branches)>> ActorsWithBranchesAsync(string permissionKey)
    {
        if (_branchActors.TryGetValue(permissionKey, out var cached))
            return cached;
        var holders = (await _permissions.UsersHoldingAsync(permissionKey)).Where(u => u.IsActive).ToList();
        var ids = holders.Select(u => u.Id).ToList();
        var rows = await _context.UserBranches.AsNoTracking().Where(x => ids.Contains(x.UserId))
            .Select(x => new { x.UserId, x.BranchId }).ToListAsync();
        var list = holders.Select(u =>
        {
            var set = rows.Where(r => r.UserId == u.Id).Select(r => r.BranchId).ToHashSet();
            if (u.ManagedBranchId is int m)
                set.Add(m);
            return (u, set);
        }).Where(x => x.set.Count > 0).ToList();
        return _branchActors[permissionKey] = list;
    }

    public async Task<List<ApplicationUser>> BranchActorsAsync(int branchId, string permissionKey) =>
        (await ActorsWithBranchesAsync(permissionKey)).Where(x => x.Branches.Contains(branchId)).Select(x => x.User).ToList();

    public async Task<HashSet<int>> ActorBranchIdsAsync(ApplicationUser user, string permissionKey) =>
        await _permissions.UserHoldsAsync(user, permissionKey)
            ? await ResponsibleBranchIdsAsync(user.Id)
            : new HashSet<int>();

    public async Task<HashSet<int>> BranchesWithActorsAsync(string permissionKey) =>
        (await ActorsWithBranchesAsync(permissionKey)).SelectMany(x => x.Branches).ToHashSet();
}
