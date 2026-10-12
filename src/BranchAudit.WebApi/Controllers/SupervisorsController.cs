using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Supervisors — admin: view Supervisor-role users and their active status. Was
/// QualityManagerController's Supervisors/CreateSupervisor/EditSupervisorBranches/
/// UpdateSupervisorBranches/ToggleSupervisorActive actions.
///
/// 2026-09-15 (later same day): the "add supervisor" form (own Create action) was removed
/// from this resource — creating a Supervisor-role account now happens exclusively on
/// EmployeesController.Create (role = Supervisor), the same single entry point used for
/// every other role.
///
/// 2026-09-19: EditBranches/UpdateBranches (branch assignment) were removed entirely — the
/// visits/scheduling rework dropped the SupervisorBranch restriction everywhere it was
/// enforced (VisitsController.SelectBranch, SubmitAuditCommandHandler), so a screen for
/// managing "which branches can this supervisor visit" no longer does anything meaningful:
/// every supervisor can already visit every active branch. Removed rather than left disabled,
/// since a working screen that edits a table nothing reads anymore would be actively
/// misleading (an admin could reasonably believe checking/unchecking branches here still
/// restricts something). SupervisorBranch itself is untouched in the DB — see
/// VisitsController/CLAUDE.md for where visit scheduling now lives instead. This controller now
/// only manages activation status.
/// </summary>
[Authorize(Policy = Policies.ManageSupervisors)]
public class SupervisorsController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IApplicationDbContext _context;

    public SupervisorsController(UserManager<ApplicationUser> userManager, IApplicationDbContext context)
    {
        _userManager = userManager;
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var vm = await LoadSupervisorsViewModelAsync();
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(string supervisorId)
    {
        var user = await _userManager.FindByIdAsync(supervisorId);
        if (user is null || !await PermissionHolders.UserAsync(_context, _userManager, user, Policies.SubmitVisits))
            return NotFound();

        user.IsActive = !user.IsActive;
        await _userManager.UpdateAsync(user);

        return RedirectToAction(nameof(Index));
    }

    private async Task<SupervisorsViewModel> LoadSupervisorsViewModelAsync()
    {
        var supervisorUsers = await PermissionHolders.UsersAsync(_context, _userManager, Policies.SubmitVisits);

        var rows = supervisorUsers
            .OrderBy(u => u.FullName)
            .Select(u => new SupervisorRow
            {
                Id = u.Id,
                FullName = u.FullName,
                Email = u.Email ?? string.Empty,
                IsActive = u.IsActive
            })
            .ToList();

        return new SupervisorsViewModel
        {
            Supervisors = rows
        };
    }
}
