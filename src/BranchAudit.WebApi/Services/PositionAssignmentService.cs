using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>What the «القسم ← المسمى» steps posted (Employees/Create and Employees/Update).</summary>
/// <param name="PreviousHolderPositionId">Replacing a department manager: the position the current holder(s) move to.</param>
/// <param name="BranchIds">2026-10-10 (phase 4): the «فروعه» branches (→ UserBranch rows); only used when the position has a
/// «فروعه»-scoped permission. The branch MANAGER (ManagedBranchId) is set on the Branches screen, never here.</param>
public sealed record PositionChoice(int PositionId, bool ReplaceManager, int? PreviousHolderPositionId, IReadOnlyList<int> BranchIds);

/// <summary>
/// 2026-10-09 (positions plan, phase 3): THE rules for putting a user on a position — used by Employees/Create and
/// Employees/Update, validated before anything is saved:
///   • the position is active, its department active; «مسؤول النظام» is never given/taken here (DB only);
///   • nobody changes their own position; a SystemAdmin's position never changes here;
///   • a «مدير القسم» position held by another active user needs «استبدال المدير الحالي» AND the position the current
///     holder(s) move to (never left without a position — they would fall back to their old role);
///   • a user who manages a branch can only move to a position with a «فروعه» permission (replace them on the branch first);
///   • the last active holder of ManageCompanySettings can't lose it.
/// Applying keeps the legacy columns in sync: DepartmentId = the position's department, ManagedDepartmentId = that
/// department when it is a «مدير القسم» position (decision taken with the owner: the column stays the source of truth
/// for "the department manager"), the «فروعه» branches = UserBranch rows (2026-10-10; ManagedBranchId is set only on the Branches screen), and the Identity role =
/// the position's LegacyRole (nothing for a non-seeded position — roles now only matter for SystemAdmin and the
/// no-position safety net). Security stamp + permission cache refreshed for everyone touched.
/// </summary>
public class PositionAssignmentService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPermissionService _permissions;

    public PositionAssignmentService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IPermissionService permissions)
    {
        _context = context;
        _userManager = userManager;
        _permissions = permissions;
    }

    // ---- picker ----

    /// <summary>The department chips + position cards + branches for the picker (active only; the edited user's current
    /// position is kept even when inactive so the page can show it).</summary>
    public async Task<PositionPickerModel> BuildPickerAsync(ApplicationUser? editing, PositionChoice? posted, int firstStep, string? lockedReason)
    {
        var currentPositionId = editing?.PositionId;
        var departments = await _context.Departments.Where(d => d.IsActive)
            .OrderBy(d => d.Name)
            .Select(d => new { d.Id, d.Name, d.NameEn })
            .ToListAsync();
        var activeDepartmentIds = departments.Select(d => d.Id).ToHashSet();

        var positions = await _context.Positions
            .Where(p => (p.IsActive && (p.DepartmentId == null || activeDepartmentIds.Contains(p.DepartmentId.Value)))
                        || p.Id == currentPositionId)
            .Where(p => p.LegacyRole != UserRole.SystemAdmin || p.Id == currentPositionId)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new
            {
                p.Id, p.Name, p.NameEn, p.DepartmentId, p.IsDepartmentManager,
                ParentName = p.ReportsTo == null ? null : p.ReportsTo.Name,
                ParentNameEn = p.ReportsTo == null ? null : p.ReportsTo.NameEn,
                Grants = p.Permissions.Select(g => new { g.PermissionKey, g.Scope }).ToList()
            })
            .ToListAsync();

        var positionIds = positions.Select(p => p.Id).ToList();
        var holders = await _userManager.Users
            .Where(u => u.IsActive && u.PositionId != null && positionIds.Contains(u.PositionId.Value))
            .Select(u => new { u.Id, u.FullName, PositionId = u.PositionId!.Value })
            .ToListAsync();

        var model = new PositionPickerModel
        {
            FirstStep = firstStep,
            LockedReason = lockedReason,
            SelectedPositionId = posted?.PositionId ?? currentPositionId,
            CurrentPositionId = currentPositionId,
            ReplaceManager = posted?.ReplaceManager ?? false,
            PreviousHolderPositionId = posted?.PreviousHolderPositionId,
            SelectedBranchIds = posted?.BranchIds.ToHashSet()
                ?? (editing is null ? new HashSet<int>() : await BranchAccessService.ResponsibleBranchIdsAsync(_context, _userManager, editing.Id)),
            ManagedBranchId = editing?.ManagedBranchId,
            Departments = departments.Select(d => new PickerDepartment(d.Id, UiLanguage.Pick(d.Name, d.NameEn))).ToList(),
            Branches = await _context.Branches.Where(b => b.IsActive).OrderBy(b => b.Name)
                .Select(b => new BranchOption { Id = b.Id, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name })
                .ToListAsync()
        };
        if (positions.Any(p => p.DepartmentId == null))
            model.Departments.Add(new PickerDepartment(0, UiText.T("على مستوى الشركة")));

        foreach (var p in positions)
        {
            var others = holders.Where(h => h.PositionId == p.Id && h.Id != editing?.Id).ToList();
            model.Positions.Add(new PickerPosition
            {
                Id = p.Id,
                DepartmentId = p.DepartmentId ?? 0,
                Name = UiLanguage.Pick(p.Name, p.NameEn),
                IsManager = p.IsDepartmentManager,
                ReportsToName = p.ParentName is null ? null : UiLanguage.Pick(p.ParentName, p.ParentNameEn),
                HasBranchScope = p.Grants.Any(g => g.Scope == PermissionScope.Branches),
                OtherHolderNames = p.IsDepartmentManager ? others.Select(h => h.FullName).ToList() : new List<string>(),
                Permissions = p.Grants
                    .Select(g => (Def: PermissionCatalog.Find(g.PermissionKey), g.Scope))
                    .Where(x => x.Def is not null)
                    .OrderBy(x => x.Def!.Group).ThenBy(x => PermissionCatalog.All.ToList().IndexOf(x.Def!))
                    .Select(x => new PickerPermission(UiLanguage.IsEnglish ? x.Def!.LabelEn : x.Def!.LabelAr, ScopeLabels.Short(x.Scope), x.Scope.ToString()))
                    .ToList()
            });
        }
        return model;
    }

    // ---- validate + apply ----

    /// <summary>Errors (Arabic, through UiText) — empty when the choice can be applied. <paramref name="user"/> null = a new employee.</summary>
    public async Task<List<string>> ValidateAsync(ApplicationUser? user, PositionChoice choice, string actorId)
    {
        var errors = new List<string>();
        var position = await _context.Positions.Include(p => p.Department).Include(p => p.Permissions)
            .FirstOrDefaultAsync(p => p.Id == choice.PositionId);
        var unchanged = user is not null && user.PositionId == choice.PositionId;

        if (position is null || (!unchanged && (!position.IsActive || position.Department is { IsActive: false })))
        {
            errors.Add(UiText.T("المسمى الوظيفي المحدد غير صالح أو غير نشط."));
            return errors;
        }
        if (!unchanged)
        {
            if (position.LegacyRole == UserRole.SystemAdmin)
                errors.Add(UiText.T("مسمى «مسؤول النظام» مش بيتدي ولا بيتشال من هنا."));
            if (user is not null && user.Id == actorId)
                errors.Add(UiText.T("مش ممكن تغيّر المسمى الوظيفي بتاعك إنت."));
            if (user is not null && await _userManager.IsInRoleAsync(user, nameof(UserRole.SystemAdmin)))
                errors.Add(UiText.T("مسمى «مسؤول النظام» مش بيتدي ولا بيتشال من هنا."));
        }

        var hasBranchScope = position.Permissions.Any(g => g.Scope == PermissionScope.Branches);

        // Department manager taken → replace + where the current holder(s) go.
        if (position.IsDepartmentManager)
        {
            var holders = await HoldersAsync(position.Id, user?.Id);
            if (holders.Count > 0)
            {
                if (!choice.ReplaceManager)
                    errors.Add(UiText.T("المسمى ده عليه دلوقتي {0} — علّم «أيوه، استبدل المدير الحالي» عشان تكمل.", string.Join("، ", holders.Select(h => h.FullName))));
                else
                {
                    var target = choice.PreviousHolderPositionId is int pid
                        ? await _context.Positions.Include(p => p.Permissions).Include(p => p.Department).FirstOrDefaultAsync(p => p.Id == pid)
                        : null;
                    if (target is null || !target.IsActive || target.Id == position.Id || target.IsDepartmentManager
                        || target.LegacyRole == UserRole.SystemAdmin || target.Department is { IsActive: false })
                        errors.Add(UiText.T("اختار المسمى اللي المدير الحالي هيتنقل له (مسمى نشط، مش مدير قسم)."));
                    else if (holders.Any(h => h.ManagedBranchId.HasValue) && target.Permissions.All(g => g.Scope != PermissionScope.Branches))
                        errors.Add(UiText.T("المدير الحالي مسؤول عن فرع — المسمى الجديد بتاعه لازم يكون فيه صلاحية بنطاق «فروعه»، أو غيّر مدير الفرع الأول من شاشة الفروع."));
                    if (holders.Any(h => h.Id == actorId))
                        errors.Add(UiText.T("مش ممكن تغيّر المسمى الوظيفي بتاعك إنت."));
                }
            }
        }

        // «فروعه» branches (2026-10-10, phase 4): any number, all active. Several users may share a branch (e.g. area
        // managers); the one branch MANAGER is still assigned on the Branches screen.
        if (hasBranchScope && choice.BranchIds.Count > 0)
        {
            var ids = choice.BranchIds.Distinct().ToList();
            if (await _context.Branches.CountAsync(b => ids.Contains(b.Id) && b.IsActive) != ids.Count)
                errors.Add(UiText.T("الفرع المحدد غير صالح أو غير نشط."));
        }
        if (!hasBranchScope && user?.ManagedBranchId is int managedBranchId && !unchanged)
        {
            var branchName = await _context.Branches.Where(b => b.Id == managedBranchId)
                .Select(b => UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name).FirstOrDefaultAsync();
            errors.Add(UiText.T("الموظف ده مدير فرع «{0}» — عيّن مدير تاني للفرع ده الأول (من شاشة الفروع) وبعدين غيّر المسمى.", branchName ?? "-"));
        }

        // Last holder of the company settings (logo/watermark) — someone must keep it.
        if (user is not null && !unchanged && user.IsActive
            && await _permissions.UserHoldsAsync(user, PermissionCatalog.ManageCompanySettings)
            && position.Permissions.All(g => g.PermissionKey != PermissionCatalog.ManageCompanySettings))
        {
            var activeHolders = (await _permissions.UsersHoldingAsync(PermissionCatalog.ManageCompanySettings)).Count(u => u.IsActive);
            if (activeHolders <= 1)
                errors.Add(UiText.T("ده آخر موظف نشط ماسك صلاحية «شعار الشركة والعلامة المائية» — اديها لمسمى تاني الأول."));
        }

        return errors;
    }

    /// <summary>Applies a validated choice to an existing (already created) user. Returns the names of the previous
    /// holders that were moved (for the toast).</summary>
    public async Task<List<string>> ApplyAsync(ApplicationUser user, PositionChoice choice)
    {
        var position = await _context.Positions.Include(p => p.Permissions).FirstAsync(p => p.Id == choice.PositionId);
        var moved = new List<string>();

        if (position.IsDepartmentManager && choice.ReplaceManager && choice.PreviousHolderPositionId is int targetId)
        {
            var target = await _context.Positions.FirstAsync(p => p.Id == targetId);
            var targetHasBranches = await _context.PositionPermissions.AnyAsync(g => g.PositionId == targetId && g.Scope == PermissionScope.Branches);
            foreach (var holder in await HoldersAsync(position.Id, user.Id))
            {
                await PlaceAsync(holder, target);
                if (!targetHasBranches)
                    await SetBranchesAsync(holder.Id, Array.Empty<int>());
                moved.Add(holder.FullName);
            }
        }

        var hasBranchScope = position.Permissions.Any(g => g.Scope == PermissionScope.Branches);
        await PlaceAsync(user, position);
        await SetBranchesAsync(user.Id, hasBranchScope ? choice.BranchIds : Array.Empty<int>());
        return moved;
    }

    /// <summary>2026-10-10 (phase 4): replaces the user's UserBranch rows (the «فروعه» set beyond ManagedBranchId).</summary>
    private async Task SetBranchesAsync(string userId, IReadOnlyList<int> branchIds)
    {
        var wanted = branchIds.Distinct().ToHashSet();
        var rows = await _context.UserBranches.Where(x => x.UserId == userId).ToListAsync();
        foreach (var row in rows.Where(r => !wanted.Contains(r.BranchId)))
            _context.UserBranches.Remove(row);
        foreach (var id in wanted.Where(id => rows.All(r => r.BranchId != id)))
            _context.UserBranches.Add(new UserBranch { UserId = userId, BranchId = id });
        await _context.SaveChangesAsync(CancellationToken.None);
        _permissions.InvalidateUser(userId);
    }

    private Task<List<ApplicationUser>> HoldersAsync(int positionId, string? exceptUserId) =>
        _userManager.Users.Where(u => u.IsActive && u.PositionId == positionId && u.Id != (exceptUserId ?? "")).ToListAsync();

    private async Task PlaceAsync(ApplicationUser user, Position position)
    {
        var changed = user.PositionId != position.Id;
        user.PositionId = position.Id;
        user.DepartmentId = position.DepartmentId;

        if (position.IsDepartmentManager && position.DepartmentId is int departmentId)
        {
            // ManagedDepartmentId stays the source of truth — exactly one manager per department.
            foreach (var other in await _userManager.Users.Where(u => u.ManagedDepartmentId == departmentId && u.Id != user.Id).ToListAsync())
            {
                other.ManagedDepartmentId = null;
                await _userManager.UpdateAsync(other);
            }
            user.ManagedDepartmentId = departmentId;
        }
        else
        {
            user.ManagedDepartmentId = null;
        }
        await _userManager.UpdateAsync(user);

        // Identity role = the position's legacy role (none for a non-seeded position). Never touches SystemAdmin.
        var roles = await _userManager.GetRolesAsync(user);
        var wanted = position.LegacyRole?.ToString();
        var toRemove = roles.Where(r => r != wanted && r != nameof(UserRole.SystemAdmin)).ToList();
        if (toRemove.Count > 0)
            await _userManager.RemoveFromRolesAsync(user, toRemove);
        if (wanted is not null && !roles.Contains(wanted))
            await _userManager.AddToRoleAsync(user, wanted);

        if (changed || toRemove.Count > 0)
            await _userManager.UpdateSecurityStampAsync(user);
        _permissions.InvalidateUser(user.Id);
    }
}

/// <summary>Arabic short labels of a scope (pass through UiText/L for display).</summary>
public static class ScopeLabels
{
    public static string ShortAr(PermissionScope scope) => scope switch
    {
        PermissionScope.Own => "خاص",
        PermissionScope.Department => "قسمه",
        PermissionScope.Branches => "فروعه",
        _ => "الكل"
    };

    public static string Short(PermissionScope scope) => UiText.T(ShortAr(scope));

    /// <summary>site.css-free Tailwind classes per scope (matrix cells, summary pills) — same look as the mockups.</summary>
    public static string Css(PermissionScope? scope) => scope switch
    {
        null => "border border-dashed border-[rgb(var(--rgb-border-strong))] text-[rgb(var(--rgb-text-faint))]",
        PermissionScope.Own => "border border-[rgb(var(--rgb-border-strong))] bg-[rgb(var(--rgb-surface-2))] text-[rgb(var(--rgb-text-secondary))]",
        PermissionScope.Department => "border border-[rgb(var(--rgb-accent)/35%)] bg-[rgb(var(--rgb-accent)/12%)] text-[rgb(var(--rgb-accent-text))]",
        PermissionScope.Branches => "border border-[rgb(var(--rgb-accent)/55%)] bg-[rgb(var(--rgb-accent)/28%)] text-[rgb(var(--rgb-accent-text))]",
        _ => "border border-[rgb(var(--rgb-accent-600))] bg-[rgb(var(--rgb-accent-600))] text-white"
    };
}

// ---- picker view model ----

public sealed record PickerDepartment(int Id, string Name);

public sealed record PickerPermission(string Label, string ScopeLabel, string Scope);

public sealed class PickerPosition
{
    public int Id { get; set; }
    /// <summary>0 = company-wide (no department).</summary>
    public int DepartmentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsManager { get; set; }
    public string? ReportsToName { get; set; }
    public bool HasBranchScope { get; set; }
    /// <summary>Other active holders of a «مدير القسم» position (the replace warning names them).</summary>
    public List<string> OtherHolderNames { get; set; } = new();
    public List<PickerPermission> Permissions { get; set; } = new();
}

public sealed class PositionPickerModel
{
    public int FirstStep { get; set; } = 2;
    public string? LockedReason { get; set; }
    public int? SelectedPositionId { get; set; }
    public int? CurrentPositionId { get; set; }
    public bool ReplaceManager { get; set; }
    public int? PreviousHolderPositionId { get; set; }
    public HashSet<int> SelectedBranchIds { get; set; } = new();
    /// <summary>The branch the edited user manages (Branches screen) — always part of «فروعه», shown locked.</summary>
    public int? ManagedBranchId { get; set; }
    public List<PickerDepartment> Departments { get; set; } = new();
    public List<PickerPosition> Positions { get; set; } = new();
    public List<BranchOption> Branches { get; set; } = new();

    public PickerPosition? Selected => Positions.FirstOrDefault(p => p.Id == SelectedPositionId);
}
