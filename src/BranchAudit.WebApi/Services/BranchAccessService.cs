using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// "Which branches can the current user see".
/// 2026-10-10 (positions plan, phase 4): driven by the SCOPE of the user's grants — the broadest scope among the
/// branch-data permissions they hold (<see cref="BranchDataKeys"/>):
///   • All → every branch (null);
///   • Branches («فروعه») → their responsible branches = UserBranch rows ∪ ManagedBranchId;
///   • Department / Own → the branches linked to them via SupervisorBranch (the old supervisor rule; usually none).
/// Same result as phase 2 for the 7 seeded positions (QM/Ops/CEO = All, branch manager = Branches → its branch,
/// supervisor = Own/Department → SupervisorBranch, maintenance manager = Department → none, SystemAdmin = no
/// branch-data key → none). A user with no position keeps the phase-2 permission rule (its safety net = old roles).
/// Per-permission scope (incl. the people a Department/Own scope covers and the hierarchy) = IOrgScopeService.ScopeAsync.
/// </summary>
public class BranchAccessService : IBranchAccessService
{
    /// <summary>The permissions that show branch data — their broadest scope decides the branch set.</summary>
    public static readonly string[] BranchDataKeys =
    {
        PermissionCatalog.ViewTickets, PermissionCatalog.CreateTickets, PermissionCatalog.ResolveTickets, PermissionCatalog.ValidateTickets,
        PermissionCatalog.ViewAnyVisit, PermissionCatalog.ManageVisits, PermissionCatalog.SubmitVisits, PermissionCatalog.ViewExecutiveDashboard,
        PermissionCatalog.ViewMaintenance, PermissionCatalog.ViewBranchHome, PermissionCatalog.ConfirmMaintenanceWork,
        PermissionCatalog.ApproveMaintenanceSpend,
        PermissionCatalog.ViewCalibrations, PermissionCatalog.SubmitCalibrations, // 2026-10-13: coffee calibration
        PermissionCatalog.ViewSales, PermissionCatalog.EnterSales, PermissionCatalog.ApproveSalesDay, // 2026-10-21: sales
        PermissionCatalog.CreateStockRequests, PermissionCatalog.ConfirmStockReceipt, PermissionCatalog.ViewAllStockRequests, // 2026-11-22: inventory
        PermissionCatalog.ViewBranchInventory, PermissionCatalog.EnterBranchInventory, PermissionCatalog.ConfirmStockTransfer, // 2026-11-28: inventory phase 2
        PermissionCatalog.ViewMenu, PermissionCatalog.ManageBranchMenu, // 2026-11-28: menu & recipes
        PermissionCatalog.UsePos, PermissionCatalog.ViewPosOrders, PermissionCatalog.VoidPosOrders, PermissionCatalog.RefundPosOrders // 2026-12-01: POS
    };

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationService _authorization;
    private readonly IPermissionService _permissions;

    public BranchAccessService(
        IHttpContextAccessor httpContextAccessor,
        IApplicationDbContext context,
        UserManager<ApplicationUser> userManager,
        IAuthorizationService authorization,
        IPermissionService permissions)
    {
        _httpContextAccessor = httpContextAccessor;
        _context = context;
        _userManager = userManager;
        _authorization = authorization;
        _permissions = permissions;
    }

    /// <summary>The broadest scope among the user's branch-data grants; HasPosition false = use the legacy rule;
    /// Scope null = none of those keys (→ no branch).</summary>
    private async Task<(bool HasPosition, PermissionScope? Scope)> BroadestScopeAsync(string userId)
    {
        var positionId = await _permissions.GetPositionIdAsync(userId);
        if (positionId is null)
            return (false, null);
        var grants = await _permissions.GetGrantsAsync(positionId.Value);
        var scopes = BranchDataKeys.Where(grants.ContainsKey).Select(k => grants[k]).ToList();
        return (true, scopes.Count == 0 ? null : scopes.Max());
    }

    public async Task<bool> HasFullBranchAccessAsync()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        var userId = user?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user is null || userId is null)
            return false;
        var (hasPosition, scope) = await BroadestScopeAsync(userId);
        return hasPosition ? scope == PermissionScope.All : await HoldsAsync(user, Policies.ViewExecutiveDashboard);
    }

    public async Task<HashSet<int>?> GetAccessibleBranchIdsAsync()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        var userId = user?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user is null || string.IsNullOrEmpty(userId))
            return new HashSet<int>();

        var (hasPosition, scope) = await BroadestScopeAsync(userId);
        if (!hasPosition)
            return await LegacyBranchIdsAsync(user, userId);

        return scope switch
        {
            PermissionScope.All => null,
            PermissionScope.Branches => await ResponsibleBranchIdsAsync(_context, _userManager, userId),
            PermissionScope.Department or PermissionScope.Own => await SupervisorBranchIdsAsync(userId),
            _ => new HashSet<int>()
        };
    }

    public async Task<bool> CanAccessBranchAsync(int branchId)
    {
        var accessibleIds = await GetAccessibleBranchIdsAsync();
        return accessibleIds is null || accessibleIds.Contains(branchId);
    }

    /// <summary>«فروعه»: UserBranch rows ∪ ApplicationUser.ManagedBranchId.</summary>
    public static async Task<HashSet<int>> ResponsibleBranchIdsAsync(IApplicationDbContext context, UserManager<ApplicationUser> userManager, string userId)
    {
        var ids = (await context.UserBranches.Where(x => x.UserId == userId).Select(x => x.BranchId).ToListAsync()).ToHashSet();
        var managed = await userManager.Users.Where(u => u.Id == userId).Select(u => u.ManagedBranchId).FirstOrDefaultAsync();
        if (managed is int m)
            ids.Add(m);
        return ids;
    }

    private async Task<HashSet<int>> SupervisorBranchIdsAsync(string userId) =>
        (await _context.SupervisorBranches.Where(sb => sb.SupervisorId == userId).Select(sb => sb.BranchId).ToListAsync()).ToHashSet();

    private async Task<bool> HoldsAsync(ClaimsPrincipal user, string policy) =>
        (await _authorization.AuthorizeAsync(user, policy)).Succeeded;

    /// <summary>Phase-2 rule for a user without a position (permission policies → their DefaultRoles safety net).</summary>
    private async Task<HashSet<int>?> LegacyBranchIdsAsync(ClaimsPrincipal user, string userId)
    {
        if (await HoldsAsync(user, Policies.ViewExecutiveDashboard))
            return null;
        if (await HoldsAsync(user, Policies.ViewBranchHome))
        {
            var appUser = await _userManager.FindByIdAsync(userId);
            return appUser?.ManagedBranchId is int branchId ? new HashSet<int> { branchId } : new HashSet<int>();
        }
        if (await HoldsAsync(user, Policies.SubmitVisits))
            return await SupervisorBranchIdsAsync(userId);
        return new HashSet<int>();
    }
}
