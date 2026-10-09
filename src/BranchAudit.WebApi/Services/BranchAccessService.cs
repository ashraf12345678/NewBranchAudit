using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public class BranchAccessService : IBranchAccessService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public BranchAccessService(
        IHttpContextAccessor httpContextAccessor,
        IApplicationDbContext context,
        UserManager<ApplicationUser> userManager)
    {
        _httpContextAccessor = httpContextAccessor;
        _context = context;
        _userManager = userManager;
    }

    /// <summary>
    /// 2026-09-16: full/unrestricted branch access is no longer QualityManager-only.
    /// OperationsManager/MaintenanceManager get it because they have the same admin privileges as
    /// QualityManager everywhere else (Policies.cs); CEO gets it because the whole point of the
    /// role is read-only company-wide visibility (Policies.ViewExecutiveDashboard/ViewTickets) —
    /// without this, CEO/OperationsManager/MaintenanceManager would see an EMPTY ticket/branch
    /// list instead of "every branch", since the fallback further down only ever returns a
    /// specific user's own branch (BranchManager) or supervised branches (Supervisor).
    /// </summary>
    // 2026-10-06 (security fix): MaintenanceManager no longer has full access — it falls through to
    // an empty branch set, so it sees only tickets routed to the department it manages
    // (TicketsController adds those by ManagedDepartmentId, independent of branch access).
    private static bool IsFullAccessRole(System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole(nameof(UserRole.QualityManager))
        || user.IsInRole(nameof(UserRole.OperationsManager))
        || user.IsInRole(nameof(UserRole.CEO));

    public Task<bool> HasFullBranchAccessAsync()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        return Task.FromResult(user is not null && IsFullAccessRole(user));
    }

    public async Task<HashSet<int>?> GetAccessibleBranchIdsAsync()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        if (user is null)
            return new HashSet<int>();

        // QualityManager/OperationsManager/MaintenanceManager/CEO: no restriction — sees every branch.
        if (IsFullAccessRole(user))
            return null;

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
            return new HashSet<int>();

        // BranchManager: exactly one branch (ApplicationUser.ManagedBranchId).
        if (user.IsInRole(nameof(UserRole.BranchManager)))
        {
            var appUser = await _userManager.FindByIdAsync(userId);
            return appUser?.ManagedBranchId is int branchId
                ? new HashSet<int> { branchId }
                : new HashSet<int>();
        }

        // Supervisor: every branch linked via SupervisorBranch.
        if (user.IsInRole(nameof(UserRole.Supervisor)))
        {
            var branchIds = await _context.SupervisorBranches
                .Where(sb => sb.SupervisorId == userId)
                .Select(sb => sb.BranchId)
                .ToListAsync();
            return branchIds.ToHashSet();
        }

        return new HashSet<int>();
    }

    public async Task<bool> CanAccessBranchAsync(int branchId)
    {
        var accessibleIds = await GetAccessibleBranchIdsAsync();
        return accessibleIds is null || accessibleIds.Contains(branchId);
    }
}
