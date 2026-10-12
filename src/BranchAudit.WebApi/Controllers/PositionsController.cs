using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Positions («المسميات الوظيفية») — 2026-10-09 (positions plan, phase 3). SystemAdmin only
/// (ManagePositions, fixed in code — decision 6). Create / edit / soft delete / restore (forms on the
/// «الأقسام والمسميات» page, PositionRules) and «الهيكل التنظيمي» (Hierarchy + SetParent, design 03).
/// A «مدير القسم» position keeps ApplicationUser.ManagedDepartmentId in sync (the column stays the source of
/// truth for "the department manager" — owner's decision). Every change drops the permission cache.
/// </summary>
[Authorize(Policy = Policies.ManagePositions)]
public class PositionsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPermissionService _permissions;

    public PositionsController(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IPermissionService permissions)
    {
        _context = context;
        _userManager = userManager;
        _permissions = permissions;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(int departmentId, string name, string? nameEn, int? reportsToPositionId, bool isManager, string? returnUrl)
    {
        int? department = departmentId == 0 ? null : departmentId;
        var errors = await PositionRules.ValidateAsync(_context, null, name, department, isManager, reportsToPositionId);
        if (errors.Count > 0)
            return Back(returnUrl, string.Join(" ", errors));

        var sort = (await _context.Positions.MaxAsync(p => (int?)p.SortOrder) ?? 0) + 10;
        _context.Positions.Add(new Position
        {
            Name = name.Trim(),
            NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(),
            DepartmentId = department,
            IsDepartmentManager = isManager,
            ReportsToPositionId = reportsToPositionId,
            IsActive = true,
            SortOrder = sort
        });
        await _context.SaveChangesAsync(CancellationToken.None);
        _permissions.InvalidateAll();
        TempData["ToastSuccess"] = UiText.T("تم إضافة المسمى — حدد صلاحياته من صفحة الصلاحيات.");
        return Back(returnUrl, null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, string name, string? nameEn, int? reportsToPositionId, bool isManager, string? returnUrl)
    {
        var position = await _context.Positions.FirstOrDefaultAsync(p => p.Id == id);
        if (position is null)
            return NotFound();
        if (position.LegacyRole == UserRole.SystemAdmin)
            return Back(returnUrl, UiText.T("مسمى «مسؤول النظام» مش بيتعدل من هنا."));

        var errors = await PositionRules.ValidateAsync(_context, id, name, position.DepartmentId, isManager, reportsToPositionId);
        var holders = await _userManager.Users.Where(u => u.IsActive && u.PositionId == id).ToListAsync();
        if (isManager && !position.IsDepartmentManager && holders.Count > 1)
            errors.Add(UiText.T("المسمى عليه {0} موظفين — «مدير القسم» يتمسك من موظف واحد بس. انقل الباقيين الأول.", holders.Count));
        if (errors.Count > 0)
            return Back(returnUrl, string.Join(" ", errors));

        position.Name = name.Trim();
        position.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        position.ReportsToPositionId = reportsToPositionId;
        var managerChanged = position.IsDepartmentManager != isManager;
        position.IsDepartmentManager = isManager;
        await _context.SaveChangesAsync(CancellationToken.None);

        if (managerChanged && position.DepartmentId is int departmentId)
        {
            // ManagedDepartmentId follows the «مدير القسم» position.
            if (isManager)
            {
                foreach (var other in await _userManager.Users.Where(u => u.ManagedDepartmentId == departmentId).ToListAsync())
                {
                    other.ManagedDepartmentId = null;
                    await _userManager.UpdateAsync(other);
                }
            }
            foreach (var holder in holders)
            {
                holder.ManagedDepartmentId = isManager ? departmentId : null;
                await _userManager.UpdateAsync(holder);
            }
        }

        _permissions.InvalidateAll();
        TempData["ToastSuccess"] = UiText.T("تم تعديل المسمى.");
        return Back(returnUrl, null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? returnUrl)
    {
        var position = await _context.Positions.FirstOrDefaultAsync(p => p.Id == id);
        if (position is null)
            return NotFound();

        var refusal = await PositionRules.DeleteRefusalAsync(_context, _userManager.Users, position);
        if (refusal is not null)
            return Back(returnUrl, refusal);

        position.IsActive = false;
        await _context.SaveChangesAsync(CancellationToken.None);
        _permissions.InvalidateAll();
        TempData["ToastSuccess"] = UiText.T("تم حذف المسمى — تقدر تسترجعه من «عرض المحذوفة».");
        return Back(returnUrl, null);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id, string? returnUrl)
    {
        var position = await _context.Positions.Include(p => p.Department).FirstOrDefaultAsync(p => p.Id == id);
        if (position is null)
            return NotFound();

        if (position.Department is { IsActive: false })
            return Back(returnUrl, UiText.T("القسم بتاع المسمى ده محذوف — استرجع القسم الأول."));
        if (position.IsDepartmentManager && await _context.Positions.AnyAsync(p => p.DepartmentId == position.DepartmentId && p.IsDepartmentManager && p.IsActive))
            return Back(returnUrl, UiText.T("القسم ده له مسمى «مدير القسم» بالفعل — مسمى واحد بس."));
        if (position.ReportsToPositionId is int parentId && !await _context.Positions.AnyAsync(p => p.Id == parentId && p.IsActive))
            position.ReportsToPositionId = null; // its parent was deleted meanwhile — restored at the top; re-attach on «الهيكل التنظيمي»

        position.IsActive = true;
        await _context.SaveChangesAsync(CancellationToken.None);
        _permissions.InvalidateAll();
        TempData["ToastSuccess"] = UiText.T("تم استرجاع المسمى.");
        return Back(returnUrl, null);
    }

    /// <summary>«الهيكل التنظيمي» — the indented tree of active positions (roots first: CEO at the top), the selected
    /// position's «يتبع», who is under it, and what the hierarchy does (visibility / escalation / approval).</summary>
    [HttpGet]
    public async Task<IActionResult> Hierarchy(int? id)
    {
        var positions = await _context.Positions.Where(p => p.IsActive)
            .Select(p => new { p.Id, p.Name, p.NameEn, p.ReportsToPositionId, p.IsDepartmentManager, p.SortOrder, p.LegacyRole,
                DepartmentName = p.Department == null ? null : p.Department.Name, DepartmentNameEn = p.Department == null ? null : p.Department.NameEn })
            .ToListAsync();
        var holderCounts = (await _userManager.Users.Where(u => u.IsActive && u.PositionId != null)
                .Select(u => u.PositionId!.Value).ToListAsync())
            .GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var ids = positions.Select(p => p.Id).ToHashSet();
        var parentOf = positions.ToDictionary(p => p.Id, p => p.ReportsToPositionId is int r && ids.Contains(r) ? r : (int?)null);

        var vm = new HierarchyViewModel();
        void Walk(int? parent, int depth)
        {
            foreach (var p in positions.Where(p => parentOf[p.Id] == parent).OrderBy(p => p.SortOrder).ThenBy(p => p.Name))
            {
                vm.Nodes.Add(new HierarchyNode
                {
                    Id = p.Id,
                    Name = UiLanguage.Pick(p.Name, p.NameEn),
                    DepartmentName = p.DepartmentName is null ? null : UiLanguage.Pick(p.DepartmentName, p.DepartmentNameEn),
                    IsManager = p.IsDepartmentManager,
                    HolderCount = holderCounts.GetValueOrDefault(p.Id),
                    Depth = depth,
                    IsRootLike = depth == 0 && p.LegacyRole == UserRole.CEO
                });
                if (depth < 50)
                    Walk(p.Id, depth + 1);
            }
        }
        Walk(null, 0);

        var selectedId = id ?? vm.Nodes.FirstOrDefault(n => n.IsManager)?.Id ?? vm.Nodes.FirstOrDefault()?.Id;
        var selected = positions.FirstOrDefault(p => p.Id == selectedId);
        if (selected is not null)
        {
            vm.SelectedId = selected.Id;
            vm.SelectedName = UiLanguage.Pick(selected.Name, selected.NameEn);
            vm.SelectedParentId = parentOf[selected.Id];
            vm.SelectedParentName = vm.SelectedParentId is int sp ? vm.Nodes.First(n => n.Id == sp).Name : null;
            vm.SelectedIsSystemAdmin = selected.LegacyRole == UserRole.SystemAdmin;
            vm.Children = vm.Nodes.Where(n => parentOf[n.Id] == selected.Id)
                .Select(n => new HierarchyChild(n.Name, n.HolderCount)).ToList();
            vm.ParentOptions = vm.Nodes
                .Where(n => n.Id != selected.Id && !PositionRules.IsDescendant(parentOf, n.Id, selected.Id))
                .Select(n => new PositionOptionRow { Id = n.Id, Name = n.Name, DepartmentName = n.DepartmentName })
                .ToList();
        }
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetParent(int id, int? reportsToPositionId)
    {
        var position = await _context.Positions.FirstOrDefaultAsync(p => p.Id == id && p.IsActive);
        if (position is null)
            return NotFound();

        var errors = await PositionRules.ValidateAsync(_context, id, position.Name, position.DepartmentId, position.IsDepartmentManager, reportsToPositionId);
        if (errors.Count > 0)
        {
            TempData["ToastError"] = string.Join(" ", errors);
            return RedirectToAction(nameof(Hierarchy), new { id });
        }

        position.ReportsToPositionId = reportsToPositionId;
        await _context.SaveChangesAsync(CancellationToken.None);
        _permissions.InvalidateAll();
        TempData["ToastSuccess"] = UiText.T("تم تعديل «يتبع».");
        return RedirectToAction(nameof(Hierarchy), new { id });
    }

    private IActionResult Back(string? returnUrl, string? error)
    {
        if (error is not null)
            TempData["ToastError"] = error;
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Departments");
    }
}
