using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Services;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Departments (teams). New 2026-09-16 — lets a manually-created ticket be routed to
/// a team (e.g. "الصيانة", "التشغيل") instead of only ever being implicitly worked by the
/// ticket's branch manager. QualityManager-only admin screen, same simple-action style as
/// BranchesController/EmployeesController/SupervisorsController (no MediatR command — this
/// codebase already does its admin CRUD this way for consistency, see CLAUDE.md).
///
/// Manager assignment follows the exact same diff-and-update pattern
/// BranchesController.Create/Edit/Update already uses for ManagedBranchId, just against
/// ApplicationUser.ManagedDepartmentId instead — with one difference: a department's manager can
/// be *any* role (Supervisor/BranchManager/QualityManager), not just BranchManager, since the
/// whole point of a department is to let ticket resolution be handled by someone other than the
/// ticket's own branch manager (see TicketsController.Resolve's department-aware check).
/// </summary>
[Authorize(Policy = Policies.ManageDepartments)]
public class DepartmentsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IDepartmentSetupService _setup;

    public DepartmentsController(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        IDepartmentSetupService setup)
    {
        _context = context;
        _userManager = userManager;
        _setup = setup;
    }

    /// <summary>
    /// 2026-10-07: «دور القسم في النظام» — one department per flag. A save that would give the flag
    /// to a second department is rejected (never moved automatically: moving the maintenance flag
    /// changes where new work orders go). The DB enforces the same with filtered unique indexes.
    /// </summary>
    private async Task<string?> ValidateSystemRoleAsync(DepartmentSystemRole systemRole, int? departmentId)
    {
        if (!Enum.IsDefined(systemRole))
            return UiText.T("دور القسم المحدد غير صالح.");
        if (systemRole == DepartmentSystemRole.None)
            return null;

        var holder = await _context.Departments.WithSystemRole(systemRole)
            .Where(d => d.Id != departmentId)
            .Select(d => new { d.Name, d.NameEn })
            .FirstOrDefaultAsync();
        return holder is null
            ? null
            : UiText.T("«{0}» الحالي هو «{1}» — شيل العلامة منه الأول (تعديل القسم ده → «عادي») وبعدين علّم القسم الجديد.",
                UiText.T(RoleDepartmentMapping.LabelAr(systemRole)), UiLanguage.Pick(holder.Name, holder.NameEn));
    }

    /// <summary>
    /// 2026-10-07: once a department gets a system role, the members of the matching roles point at it
    /// (ApplicationUser.DepartmentId — "department follows role", see RoleDepartmentMapping). The
    /// department's MANAGER (ManagedDepartmentId) is never touched here: that decides who sees which
    /// tickets and is changed only through the «مدير القسم» picker.
    /// </summary>
    private async Task<int> RepointMembersAsync(Department department)
    {
        if (department.SystemRole == DepartmentSystemRole.None || !department.IsActive)
            return 0;

        var changed = 0;
        foreach (var role in RoleDepartmentMapping.RolesFor(department.SystemRole))
        {
            foreach (var user in await _userManager.GetUsersInRoleAsync(role.ToString()))
            {
                if (user.DepartmentId == department.Id)
                    continue;
                user.DepartmentId = department.Id;
                await _userManager.UpdateAsync(user);
                changed++;
            }
        }
        return changed;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var vm = await LoadDepartmentsViewModelAsync();
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string? nameEn, string? managerUserId,
        DepartmentSystemRole systemRole = DepartmentSystemRole.None)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            var vm = await LoadDepartmentsViewModelAsync();
            vm.ErrorMessages.Add(UiText.T("اسم القسم مطلوب."));
            return View(nameof(Index), vm);
        }

        if (await _context.Departments.AnyAsync(d => d.Name == name.Trim()))
        {
            var vm = await LoadDepartmentsViewModelAsync();
            vm.ErrorMessages.Add(UiText.T("يوجد قسم بنفس الاسم بالفعل."));
            return View(nameof(Index), vm);
        }

        var systemRoleError = await ValidateSystemRoleAsync(systemRole, null);
        if (systemRoleError is not null)
        {
            var vm = await LoadDepartmentsViewModelAsync();
            vm.ErrorMessages.Add(systemRoleError);
            return View(nameof(Index), vm);
        }

        // لو تم اختيار مدير قسم من القائمة، تأكد إنه موظف نشط ومش مدير قسم تاني بالفعل
        ApplicationUser? manager = null;
        if (!string.IsNullOrWhiteSpace(managerUserId))
        {
            manager = await _userManager.FindByIdAsync(managerUserId);
            var isValidManager = manager is not null && manager.IsActive && !manager.ManagedDepartmentId.HasValue;

            if (!isValidManager)
            {
                var vm = await LoadDepartmentsViewModelAsync();
                vm.ErrorMessages.Add(UiText.T("مدير القسم المحدد غير صالح أو يدير قسمًا آخر بالفعل."));
                return View(nameof(Index), vm);
            }
        }

        var department = new Department
        {
            Name = name.Trim(),
            NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(),
            IsActive = true,
            SystemRole = systemRole
        };
        _context.Departments.Add(department);
        await _context.SaveChangesAsync(CancellationToken.None);

        // اربط مدير القسم المختار (لو فيه) بالقسم اللي اتعمل دلوقتي — لازم بعد الحفظ عشان نعرف Department.Id
        if (manager is not null)
        {
            manager.ManagedDepartmentId = department.Id;
            await _userManager.UpdateAsync(manager);
        }

        await RepointMembersAsync(department);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var department = await _context.Departments.FirstOrDefaultAsync(d => d.Id == id);
        if (department is null)
            return NotFound();

        var vm = await LoadDepartmentEditViewModelAsync(department);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, string name, string? nameEn, bool isActive, string? managerUserId,
        DepartmentSystemRole systemRole = DepartmentSystemRole.None)
    {
        var department = await _context.Departments.FirstOrDefaultAsync(d => d.Id == id);
        if (department is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(name))
        {
            var vm = await LoadDepartmentEditViewModelAsync(department);
            vm.ErrorMessages.Add(UiText.T("اسم القسم مطلوب."));
            return View(nameof(Edit), vm);
        }

        if (await _context.Departments.AnyAsync(d => d.Id != id && d.Name == name.Trim()))
        {
            var vm = await LoadDepartmentEditViewModelAsync(department);
            vm.ErrorMessages.Add(UiText.T("يوجد قسم بنفس الاسم بالفعل."));
            return View(nameof(Edit), vm);
        }

        var systemRoleError = await ValidateSystemRoleAsync(systemRole, department.Id);
        if (systemRoleError is not null)
        {
            var vm = await LoadDepartmentEditViewModelAsync(department);
            vm.ErrorMessages.Add(systemRoleError);
            return View(nameof(Edit), vm);
        }

        // مدير القسم الحالي (لو موجود) — نفس ApplicationUser.ManagedDepartmentId المستخدم في Create
        var currentManager = await _userManager.Users.FirstOrDefaultAsync(u => u.ManagedDepartmentId == department.Id);

        var managerIdProvided = !string.IsNullOrWhiteSpace(managerUserId);
        ApplicationUser? newManager = null;

        // لو الاختيار اتغير عن المدير الحالي، تحقق إن المدير الجديد موظف نشط ومش مدير قسم تاني
        // (السماح له فقط لو مش مرتبط بأي قسم، أو مرتبط بنفس القسم ده أصلاً)
        if (managerIdProvided && managerUserId != currentManager?.Id)
        {
            newManager = await _userManager.FindByIdAsync(managerUserId!);
            var isValidManager = newManager is not null && newManager.IsActive
                && (!newManager.ManagedDepartmentId.HasValue || newManager.ManagedDepartmentId == department.Id);

            if (!isValidManager)
            {
                var vm = await LoadDepartmentEditViewModelAsync(department);
                vm.ErrorMessages.Add(UiText.T("مدير القسم المحدد غير صالح أو يدير قسمًا آخر بالفعل."));
                return View(nameof(Edit), vm);
            }
        }

        department.Name = name.Trim();
        department.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        department.IsActive = isActive;
        department.SystemRole = systemRole;

        if (!managerIdProvided)
        {
            // تم اختيار "بدون مدير" — افصل المدير الحالي لو موجود
            if (currentManager is not null)
            {
                currentManager.ManagedDepartmentId = null;
                await _userManager.UpdateAsync(currentManager);
            }
        }
        else if (newManager is not null)
        {
            // اتغير المدير: افصل القديم واربط الجديد
            if (currentManager is not null && currentManager.Id != newManager.Id)
            {
                currentManager.ManagedDepartmentId = null;
                await _userManager.UpdateAsync(currentManager);
            }

            newManager.ManagedDepartmentId = department.Id;
            await _userManager.UpdateAsync(newManager);
        }
        // لو managerIdProvided صح وnewManager null، يبقى المدير المختار هو نفسه الحالي — مفيش تغيير مطلوب

        await _context.SaveChangesAsync(CancellationToken.None);

        // 2026-10-07: an active department with a system role pulls the matching roles' members in (idempotent).
        await RepointMembersAsync(department);
        return RedirectToAction(nameof(Index));
    }

    private async Task<DepartmentsViewModel> LoadDepartmentsViewModelAsync()
    {
        var departments = await _context.Departments.OrderBy(d => d.Name).ToListAsync();
        var warnings = await _setup.GetWarningsAsync();
        var allUsers = await _userManager.Users.ToListAsync();

        var managerByDepartmentId = allUsers
            .Where(u => u.ManagedDepartmentId.HasValue)
            .GroupBy(u => u.ManagedDepartmentId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var memberCountByDepartmentId = allUsers
            .Where(u => u.DepartmentId.HasValue)
            .GroupBy(u => u.DepartmentId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        return new DepartmentsViewModel
        {
            Departments = departments.Select(d => new DepartmentRow
            {
                Id = d.Id,
                Name = d.Name,
                NameEn = d.NameEn,
                IsActive = d.IsActive,
                SystemRole = d.SystemRole,
                ManagerName = managerByDepartmentId.TryGetValue(d.Id, out var manager) ? manager.FullName : null,
                MemberCount = memberCountByDepartmentId.TryGetValue(d.Id, out var count) ? count : 0
            }).ToList(),
            AvailableManagers = allUsers
                .Where(u => u.IsActive && !u.ManagedDepartmentId.HasValue)
                .OrderBy(u => u.FullName)
                .Select(u => new AvailableManagerOption { Id = u.Id, FullName = u.FullName })
                .ToList(),
            Warnings = warnings.Maintenance.Concat(warnings.Other).ToList()
        };
    }

    private async Task<DepartmentEditViewModel> LoadDepartmentEditViewModelAsync(Department department)
    {
        var allUsers = await _userManager.Users.ToListAsync();
        var currentManager = allUsers.FirstOrDefault(u => u.ManagedDepartmentId == department.Id);

        return new DepartmentEditViewModel
        {
            DepartmentId = department.Id,
            Name = department.Name,
            NameEn = department.NameEn,
            IsActive = department.IsActive,
            SystemRole = department.SystemRole,
            CurrentManagerUserId = currentManager?.Id,
            // موظفون نشطون غير مديرين لقسم تاني، بالإضافة لمدير هذا القسم الحالي (عشان يفضل ظاهر في القائمة)
            AvailableManagers = allUsers
                .Where(u => u.IsActive && (!u.ManagedDepartmentId.HasValue || u.ManagedDepartmentId == department.Id))
                .OrderBy(u => u.FullName)
                .Select(u => new AvailableManagerOption { Id = u.Id, FullName = u.FullName })
                .ToList()
        };
    }
}
