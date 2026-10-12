using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BranchAudit.WebApi.Authorization;

/// <summary>2026-10-09 (positions plan, phase 1): "the user's position holds catalog key <see cref="Key"/>".
/// Every catalog policy (PermissionCatalog.All, same names as Policies) is exactly this requirement.</summary>
public sealed class PermissionRequirement : IAuthorizationRequirement
{
    public PermissionRequirement(string key) => Key = key;
    public string Key { get; }
}

/// <summary>
/// 2026-10-09: who holds what — a user's PositionId and a position's grants, both cached in IMemoryCache.
/// Every write that changes either (Employees create/update now; the matrix/positions screens in phase 3)
/// must call <see cref="InvalidateUser"/> / <see cref="InvalidateAll"/>.
/// </summary>
public interface IPermissionService
{
    /// <summary>The user's PositionId, or null (no position yet → the caller uses the old role rule).</summary>
    Task<int?> GetPositionIdAsync(string userId, CancellationToken ct = default);

    /// <summary>The grants of an ACTIVE position (key → scope); empty for an inactive or unknown one.</summary>
    Task<IReadOnlyDictionary<string, PermissionScope>> GetGrantsAsync(int positionId, CancellationToken ct = default);

    /// <summary>2026-10-09 (phase 2): does this user (not the signed-in principal) hold the key — for code that
    /// decides about another user (notifications, «مهامي», pickers). Same rule as the handler, incl. the
    /// no-position safety net (DefaultRoles).</summary>
    Task<bool> UserHoldsAsync(ApplicationUser user, string key, CancellationToken ct = default);

    /// <summary>2026-10-09 (phase 2): every user (active or not — callers filter IsActive, like they did with
    /// GetUsersInRoleAsync) whose active position holds the key, plus users with no position whose role is in
    /// the key's DefaultRoles. Replaces "all users in role X".</summary>
    Task<List<ApplicationUser>> UsersHoldingAsync(string key, CancellationToken ct = default);

    void InvalidateUser(string userId);

    /// <summary>Drops every cached user/position entry (any matrix, position or hierarchy change).</summary>
    void InvalidateAll();
}

public class PermissionService : IPermissionService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    // Bumped by InvalidateAll — part of every cache key, so all older entries are simply never read again.
    private static long _generation;

    private readonly IMemoryCache _cache;
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public PermissionService(IMemoryCache cache, IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _cache = cache;
        _context = context;
        _userManager = userManager;
    }

    private static string UserKey(string userId) => $"perm:{Interlocked.Read(ref _generation)}:user:{userId}";
    private static string PositionKey(int positionId) => $"perm:{Interlocked.Read(ref _generation)}:pos:{positionId}";

    public async Task<int?> GetPositionIdAsync(string userId, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(UserKey(userId), out int? cached))
            return cached;
        var positionId = await _userManager.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.PositionId)
            .FirstOrDefaultAsync(ct);
        _cache.Set(UserKey(userId), positionId, Lifetime);
        return positionId;
    }

    public async Task<IReadOnlyDictionary<string, PermissionScope>> GetGrantsAsync(int positionId, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(PositionKey(positionId), out IReadOnlyDictionary<string, PermissionScope>? cached) && cached is not null)
            return cached;
        var grants = await _context.PositionPermissions.AsNoTracking()
            .Where(p => p.PositionId == positionId && p.Position.IsActive)
            .ToDictionaryAsync(p => p.PermissionKey, p => p.Scope, ct);
        _cache.Set(PositionKey(positionId), (IReadOnlyDictionary<string, PermissionScope>)grants, Lifetime);
        return grants;
    }

    public async Task<bool> UserHoldsAsync(ApplicationUser user, string key, CancellationToken ct = default)
    {
        if (user.PositionId is int positionId)
            return (await GetGrantsAsync(positionId, ct)).ContainsKey(key);
        var definition = PermissionCatalog.Find(key);
        if (definition is null)
            return false;
        var roles = await _userManager.GetRolesAsync(user);
        return definition.DefaultRoles.Any(r => roles.Contains(r.ToString()));
    }

    public Task<List<ApplicationUser>> UsersHoldingAsync(string key, CancellationToken ct = default) =>
        PermissionHolders.UsersAsync(_context, _userManager, key, ct);

    public void InvalidateUser(string userId) => _cache.Remove(UserKey(userId));

    public void InvalidateAll() => Interlocked.Increment(ref _generation);
}

/// <summary>
/// 2026-10-09 (positions plan, phase 1): evaluates a <see cref="PermissionRequirement"/> — succeeds when the
/// user's position holds the key. SAFETY NET: a user with no PositionId yet falls back to the old role rule
/// (PermissionCatalog DefaultRoles = today's role list) and a warning is logged, so nothing changes for
/// users the backfill missed. The SystemAdmin-only administration policies are NOT this requirement
/// (fixed RequireRole(SystemAdmin) in Program.cs, decision 6).
/// </summary>
public class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    private readonly IPermissionService _permissions;
    private readonly ILogger<PermissionAuthorizationHandler> _logger;

    public PermissionAuthorizationHandler(IPermissionService permissions, ILogger<PermissionAuthorizationHandler> logger)
    {
        _permissions = permissions;
        _logger = logger;
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return;

        var positionId = await _permissions.GetPositionIdAsync(userId);
        if (positionId is null)
        {
            var definition = PermissionCatalog.Find(requirement.Key);
            _logger.LogWarning("User {UserId} has no position — permission {Key} decided by the old role rule", userId, requirement.Key);
            if (definition is not null && definition.DefaultRoles.Any(r => context.User.IsInRole(r.ToString())))
                context.Succeed(requirement);
            return;
        }

        var grants = await _permissions.GetGrantsAsync(positionId.Value);
        if (grants.ContainsKey(requirement.Key))
            context.Succeed(requirement);
    }
}

/// <summary>
/// 2026-10-09 (positions plan, phase 2): "who holds permission X" for code that only has the context + user
/// manager (static queries, controllers' people pickers). Replaces GetUsersInRoleAsync / IsInRoleAsync for
/// "who is a supervisor" (SubmitVisits), "who is a branch manager" (ViewBranchHome), etc. Same rule as the
/// authorization handler: the user's ACTIVE position's grants; a user with no position → the key's DefaultRoles.
/// Uncached (IPermissionService.UsersHoldingAsync delegates here).
/// </summary>
public static class PermissionHolders
{
    /// <summary>Every user (active or not — callers filter IsActive, as with GetUsersInRoleAsync) holding the key.</summary>
    public static async Task<List<ApplicationUser>> UsersAsync(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        string key, CancellationToken ct = default)
    {
        var positionIds = await context.PositionPermissions.AsNoTracking()
            .Where(p => p.PermissionKey == key && p.Position.IsActive)
            .Select(p => p.PositionId)
            .ToListAsync(ct);
        var users = await userManager.Users
            .Where(u => u.PositionId != null && positionIds.Contains(u.PositionId.Value))
            .ToListAsync(ct);

        // Safety net: users the backfill missed keep today's role rule.
        foreach (var role in PermissionCatalog.Find(key)?.DefaultRoles ?? Array.Empty<UserRole>())
            users.AddRange((await userManager.GetUsersInRoleAsync(role.ToString())).Where(u => u.PositionId == null));

        return users.DistinctBy(u => u.Id).ToList();
    }

    /// <summary>Does this user hold the key (uncached).</summary>
    public static async Task<bool> UserAsync(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        ApplicationUser user, string key, CancellationToken ct = default)
    {
        if (user.PositionId is int positionId)
            return await context.PositionPermissions.AnyAsync(p => p.PositionId == positionId && p.PermissionKey == key && p.Position.IsActive, ct);
        var roles = await userManager.GetRolesAsync(user);
        return PermissionCatalog.Find(key)?.DefaultRoles.Any(r => roles.Contains(r.ToString())) ?? false;
    }
}
