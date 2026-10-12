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
/// Resource: Departments («الأقسام»). 2026-10-09 (positions plan, phase 3 — design 01) rewritten as
/// «الأقسام والمسميات»: the department list + the selected department (its manager, «يتبع», positions and
/// employees). SystemAdmin only (ManageDepartments). Position create/edit/delete live in PositionsController.
///   • Create = name + English name only (no manager picker, no «دور القسم في النظام» — cancelled by the owner:
///     the manager is the holder of the «مدير القسم» position, IsMaintenance is set by SQL only).
///   • Soft delete only (IsActive = false); refused for the maintenance department, a department with active
///     members, open tickets routed to it, or pending tasks of its members. Inactive departments vanish from every
///     picker (they all filter IsActive) but old records keep their name. «عرض المحذوفة» + «استرجاع».
/// The older notes (2026-09-16 manager picker, 2026-10-07 flags) are history — see admin-resources.md.
/// </summary>
[Authorize(Policy = Policies.ManageDepartments)]
public class DepartmentsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IDepartmentSetupService _setup;

    public DepartmentsController(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IDepartmentSetupService setup)
    {
        _context = context;
        _userManager = userManager;
        _setup = setup;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? id, bool showDeleted = false)
    {
        return View(await LoadAsync(id, showDeleted));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string? nameEn)
    {
        var error = await NameErrorAsync(name, null);
        if (error is not null)
        {
            var vm = await LoadAsync(null, false);
            vm.ErrorMessages.Add(error);
            return View(nameof(Index), vm);
        }

        var department = new Department { Name = name.Trim(), NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(), IsActive = true };
        _context.Departments.Add(department);
        await _context.SaveChangesAsync(CancellationToken.None);
        TempData["ToastSuccess"] = UiText.T("تم إضافة القسم.");
        return RedirectToAction(nameof(Index), new { id = department.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rename(int id, string name, string? nameEn)
    {
        var department = await _context.Departments.FirstOrDefaultAsync(d => d.Id == id);
        if (department is null)
            return NotFound();

        var error = await NameErrorAsync(name, id);
        if (error is not null)
        {
            TempData["ToastError"] = error;
            return RedirectToAction(nameof(Index), new { id });
        }

        department.Name = name.Trim();
        department.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        await _context.SaveChangesAsync(CancellationToken.None);
        TempData["ToastSuccess"] = UiText.T("تم تعديل اسم القسم.");
        return RedirectToAction(nameof(Index), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var department = await _context.Departments.FirstOrDefaultAsync(d => d.Id == id);
        if (department is null)
            return NotFound();

        var refusal = await DeleteRefusalAsync(department);
        if (refusal is not null)
        {
            TempData["ToastError"] = refusal;
            return RedirectToAction(nameof(Index), new { id });
        }

        department.IsActive = false;
        await _context.SaveChangesAsync(CancellationToken.None);
        TempData["ToastSuccess"] = UiText.T("تم حذف القسم — تقدر تسترجعه من «عرض المحذوفة».");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id)
    {
        var department = await _context.Departments.FirstOrDefaultAsync(d => d.Id == id);
        if (department is null)
            return NotFound();

        department.IsActive = true;
        await _context.SaveChangesAsync(CancellationToken.None);
        TempData["ToastSuccess"] = UiText.T("تم استرجاع القسم.");
        return RedirectToAction(nameof(Index), new { id });
    }

    private async Task<string?> NameErrorAsync(string? name, int? id)
    {
        if (string.IsNullOrWhiteSpace(name))
            return UiText.T("اسم القسم مطلوب.");
        var trimmed = name.Trim();
        if (await _context.Departments.AnyAsync(d => d.Id != id && d.Name == trimmed))
            return UiText.T("يوجد قسم بنفس الاسم بالفعل.");
        return null;
    }

    private async Task<string?> DeleteRefusalAsync(Department department)
    {
        if (department.IsMaintenance)
            return UiText.T("ده قسم الصيانة — أوامر العمل معتمدة عليه، فمش بيتحذف.");

        var members = await _userManager.Users.Where(u => u.IsActive && u.DepartmentId == department.Id).Select(u => u.Id).ToListAsync();
        if (members.Count > 0)
            return UiText.T("في القسم {0} موظف نشط — انقلهم لقسم تاني الأول.", members.Count);

        var openTickets = await _context.Tickets.CountAsync(t => t.AssignedToDepartmentId == department.Id
            && (t.Status == TicketStatus.Open || t.Status == TicketStatus.InProgress || t.Status == TicketStatus.Reopened));
        if (openTickets > 0)
            return UiText.T("فيه {0} تذكرة مفتوحة محوّلة للقسم ده — اقفلها أو حوّلها الأول.", openTickets);

        // Tasks follow people (WorkTask.AssignedToUserId): pending tasks of anyone (active or not) still in this department.
        var allMembers = await _userManager.Users.Where(u => u.DepartmentId == department.Id).Select(u => u.Id).ToListAsync();
        var pendingTasks = await _context.WorkTasks.CountAsync(t => allMembers.Contains(t.AssignedToUserId) && t.Status != WorkTaskStatus.Done && !t.IsArchived);
        if (pendingTasks > 0)
            return UiText.T("فيه {0} مهمة لسه ما اتنفذتش على موظفين القسم ده.", pendingTasks);

        return null;
    }

    private async Task<List<string>> WarningsAsync()
    {
        var w = await _setup.GetWarningsAsync();
        return w.Maintenance.Concat(w.Other).ToList();
    }

    private async Task<DepartmentsPageViewModel> LoadAsync(int? id, bool showDeleted)
    {
        var departments = await _context.Departments
            .Where(d => showDeleted || d.IsActive)
            .OrderByDescending(d => d.IsActive).ThenBy(d => d.Name)
            .ToListAsync();
        var users = await _userManager.Users
            .Select(u => new { u.Id, u.FullName, u.IsActive, u.DepartmentId, u.ManagedDepartmentId, u.PositionId, u.ManagedBranchId })
            .ToListAsync();
        var positions = await _context.Positions
            .Select(p => new
            {
                p.Id, p.Name, p.NameEn, p.DepartmentId, p.IsDepartmentManager, p.IsActive, p.ReportsToPositionId, p.LegacyRole,
                Permissions = p.Permissions.Count()
            })
            .ToListAsync();
        var positionName = positions.ToDictionary(p => p.Id, p => UiLanguage.Pick(p.Name, p.NameEn));
        var branchNames = await _context.Branches.ToDictionaryAsync(b => b.Id, b => UiLanguage.Pick(b.Name, b.NameEn));

        var vm = new DepartmentsPageViewModel
        {
            ShowDeleted = showDeleted,
            Warnings = await WarningsAsync(),
            CompanyWidePositionCount = positions.Count(p => p.DepartmentId == null && p.IsActive),
            ParentOptions = positions.Where(p => p.IsActive)
                .OrderBy(p => p.Name)
                .Select(p => new PositionOptionRow
                {
                    Id = p.Id,
                    Name = positionName[p.Id],
                    DepartmentName = p.DepartmentId is int d && departments.FirstOrDefault(x => x.Id == d) is { } dep ? UiLanguage.Pick(dep.Name, dep.NameEn) : null
                })
                .ToList(),
            Departments = departments.Select(d => new DepartmentListItem
            {
                Id = d.Id,
                Name = UiLanguage.Pick(d.Name, d.NameEn),
                IsActive = d.IsActive,
                IsMaintenance = d.IsMaintenance,
                ManagerName = users.FirstOrDefault(u => u.IsActive && u.ManagedDepartmentId == d.Id)?.FullName,
                EmployeeCount = users.Count(u => u.IsActive && u.DepartmentId == d.Id),
                PositionCount = positions.Count(p => p.IsActive && p.DepartmentId == d.Id)
            }).ToList()
        };

        var selectedId = id ?? vm.Departments.FirstOrDefault(d => d.IsActive)?.Id;
        if (selectedId is not int sid)
            return vm;

        var department = departments.FirstOrDefault(d => d.Id == sid);
        if (sid != 0 && department is null)
            return vm;

        var managerPosition = positions.FirstOrDefault(p => sid != 0 && p.DepartmentId == sid && p.IsDepartmentManager && p.IsActive);
        var detail = new DepartmentDetail
        {
            Id = sid,
            Name = sid == 0 ? UiText.T("على مستوى الشركة") : UiLanguage.Pick(department!.Name, department.NameEn),
            NameEn = department?.NameEn,
            IsActive = department?.IsActive ?? true,
            IsMaintenance = department?.IsMaintenance ?? false,
            ManagerName = sid == 0 ? null : users.FirstOrDefault(u => u.IsActive && u.ManagedDepartmentId == sid)?.FullName,
            ManagerPositionId = managerPosition?.Id,
            ManagerPositionName = managerPosition is null ? null : positionName[managerPosition.Id],
            ReportsToName = managerPosition?.ReportsToPositionId is int parent ? positionName.GetValueOrDefault(parent) : null,
            Positions = positions
                .Where(p => (sid == 0 ? p.DepartmentId == null : p.DepartmentId == sid) && (showDeleted || p.IsActive))
                .OrderByDescending(p => p.IsActive).ThenByDescending(p => p.IsDepartmentManager).ThenBy(p => p.Name)
                .Select(p => new DepartmentPositionRow
                {
                    Id = p.Id,
                    Name = positionName[p.Id],
                    NameEn = p.NameEn,
                    IsManager = p.IsDepartmentManager,
                    IsActive = p.IsActive,
                    IsSystemAdmin = p.LegacyRole == UserRole.SystemAdmin,
                    ReportsToId = p.ReportsToPositionId,
                    ReportsToName = p.ReportsToPositionId is int r ? positionName.GetValueOrDefault(r) : null,
                    EmployeeCount = users.Count(u => u.IsActive && u.PositionId == p.Id),
                    PermissionCount = p.Permissions
                })
                .ToList(),
            Employees = users
                .Where(u => u.IsActive && (sid == 0
                    ? u.PositionId is int pid && positions.Any(p => p.Id == pid && p.DepartmentId == null)
                    : u.DepartmentId == sid))
                .OrderBy(u => u.FullName)
                .Select(u => new DepartmentEmployeeRow
                {
                    Id = u.Id,
                    Name = u.FullName,
                    PositionName = u.PositionId is int pid ? positionName.GetValueOrDefault(pid) : null,
                    BranchName = u.ManagedBranchId is int b ? branchNames.GetValueOrDefault(b) : null
                })
                .ToList()
        };
        vm.Selected = detail;
        return vm;
    }
}
