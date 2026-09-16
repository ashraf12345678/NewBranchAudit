using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Supervisors — admin: link Supervisor-role users to the branch(es) they visit.
/// Was QualityManagerController's Supervisors/CreateSupervisor/EditSupervisorBranches/
/// UpdateSupervisorBranches/ToggleSupervisorActive actions.
///
/// 2026-09-15 (later same day): the "add supervisor" form (own Create action) was removed
/// from this resource — creating a Supervisor-role account now happens exclusively on
/// EmployeesController.Create (role = Supervisor), the same single entry point used for
/// every other role. This controller now only manages what's specific to Supervisors:
/// branch assignment and activation status. It no longer needs a list of branches to render
/// a create form, so LoadSupervisorsViewModelAsync stopped populating one.
/// </summary>
[Authorize(Policy = Policies.ManageSupervisors)]
public class SupervisorsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public SupervisorsController(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var vm = await LoadSupervisorsViewModelAsync();
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> EditBranches(string supervisorId)
    {
        var user = await _userManager.FindByIdAsync(supervisorId);
        if (user is null || !await _userManager.IsInRoleAsync(user, nameof(UserRole.Supervisor)))
            return NotFound();

        var vm = await LoadSupervisorBranchesViewModelAsync(user);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateBranches(string supervisorId, List<int>? branchIds)
    {
        var user = await _userManager.FindByIdAsync(supervisorId);
        if (user is null || !await _userManager.IsInRoleAsync(user, nameof(UserRole.Supervisor)))
            return NotFound();

        var selectedIds = (branchIds ?? new List<int>()).Distinct().ToHashSet();

        var existingLinks = await _context.SupervisorBranches
            .Where(sb => sb.SupervisorId == supervisorId)
            .ToListAsync();

        // شيل الفروع اللي تم إلغاء تحديدها
        foreach (var link in existingLinks.Where(l => !selectedIds.Contains(l.BranchId)))
        {
            _context.SupervisorBranches.Remove(link);
        }

        // ضيف أي فروع جديدة تم تحديدها ولسه غير موجودة
        var existingBranchIds = existingLinks.Select(l => l.BranchId).ToHashSet();
        foreach (var branchId in selectedIds.Where(id => !existingBranchIds.Contains(id)))
        {
            _context.SupervisorBranches.Add(new SupervisorBranch
            {
                SupervisorId = supervisorId,
                BranchId = branchId
            });
        }

        await _context.SaveChangesAsync(CancellationToken.None);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(string supervisorId)
    {
        var user = await _userManager.FindByIdAsync(supervisorId);
        if (user is null || !await _userManager.IsInRoleAsync(user, nameof(UserRole.Supervisor)))
            return NotFound();

        user.IsActive = !user.IsActive;
        await _userManager.UpdateAsync(user);

        return RedirectToAction(nameof(Index));
    }

    private async Task<SupervisorsViewModel> LoadSupervisorsViewModelAsync()
    {
        var supervisorUsers = await _userManager.GetUsersInRoleAsync(nameof(UserRole.Supervisor));

        var allLinks = await _context.SupervisorBranches
            .Include(sb => sb.Branch)
            .ToListAsync();

        var rows = supervisorUsers
            .OrderBy(u => u.FullName)
            .Select(u => new SupervisorRow
            {
                Id = u.Id,
                FullName = u.FullName,
                Email = u.Email ?? string.Empty,
                IsActive = u.IsActive,
                BranchNames = allLinks
                    .Where(l => l.SupervisorId == u.Id)
                    .Select(l => l.Branch.Name)
                    .OrderBy(n => n)
                    .ToList()
            })
            .ToList();

        return new SupervisorsViewModel
        {
            Supervisors = rows
        };
    }

    private async Task<SupervisorBranchesViewModel> LoadSupervisorBranchesViewModelAsync(ApplicationUser user)
    {
        var branches = await _context.Branches.OrderBy(b => b.Name).ToListAsync();

        var assignedIds = (await _context.SupervisorBranches
                .Where(sb => sb.SupervisorId == user.Id)
                .Select(sb => sb.BranchId)
                .ToListAsync())
            .ToHashSet();

        return new SupervisorBranchesViewModel
        {
            SupervisorId = user.Id,
            SupervisorFullName = user.FullName,
            Branches = branches.Select(b => new BranchAssignmentRow
            {
                BranchId = b.Id,
                BranchName = b.Name,
                BranchCode = b.Code,
                IsAssigned = assignedIds.Contains(b.Id)
            }).ToList()
        };
    }
}
