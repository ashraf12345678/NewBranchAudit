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

    public Task<bool> HasFullBranchAccessAsync()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        return Task.FromResult(user?.IsInRole(nameof(UserRole.QualityManager)) ?? false);
    }

    public async Task<HashSet<int>?> GetAccessibleBranchIdsAsync()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        if (user is null)
            return new HashSet<int>();

        // QualityManager: no restriction — sees every branch.
        if (user.IsInRole(nameof(UserRole.QualityManager)))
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
