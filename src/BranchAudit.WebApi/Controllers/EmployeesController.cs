using BranchAudit.Application.Common.Interfaces;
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
/// Resource: Employees. New 2026-09-15 — an admin-wide list of every AspNetUsers row
/// regardless of role, plus a single "create employee" form that assigns one of the three
/// UserRole roles (Supervisor / BranchManager / QualityManager) at creation time.
///
/// This is deliberately broader than SupervisorsController, which only ever manages
/// Supervisor-role users and their branch assignments — before this, there was no admin UI at
/// all for creating BranchManager or QualityManager accounts (only Supervisor accounts had
/// one). Branch assignment for a BranchManager stays out of this controller on purpose: it's
/// done from BranchesController.Create instead (assign a manager while adding the branch),
/// the same way Supervisor-branch assignment lives on the Supervisors resource rather than here.
/// </summary>
[Authorize(Policy = Policies.ManageEmployees)]
public class EmployeesController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public EmployeesController(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var vm = await LoadEmployeesViewModelAsync();
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string fullName, string email, string password, string role)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(fullName))
            errors.Add("الاسم مطلوب.");
        if (string.IsNullOrWhiteSpace(email))
            errors.Add("البريد الإلكتروني مطلوب.");
        if (string.IsNullOrWhiteSpace(password))
            errors.Add("كلمة المرور مطلوبة.");

        if (!Enum.TryParse<UserRole>(role, out var parsedRole))
            errors.Add("الدور المحدد غير صالح.");

        if (errors.Count > 0)
        {
            var vm = await LoadEmployeesViewModelAsync();
            vm.ErrorMessages = errors;
            return View(nameof(Index), vm);
        }

        var user = new ApplicationUser
        {
            UserName = email.Trim(),
            Email = email.Trim(),
            FullName = fullName.Trim(),
            EmailConfirmed = true,
            IsActive = true
        };

        var createResult = await _userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            var vm = await LoadEmployeesViewModelAsync();
            vm.ErrorMessages = createResult.Errors.Select(e => e.Description).ToList();
            return View(nameof(Index), vm);
        }

        await _userManager.AddToRoleAsync(user, parsedRole.ToString());

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(string employeeId)
    {
        var user = await _userManager.FindByIdAsync(employeeId);
        if (user is null)
            return NotFound();

        user.IsActive = !user.IsActive;
        await _userManager.UpdateAsync(user);

        return RedirectToAction(nameof(Index));
    }

    private async Task<EmployeesViewModel> LoadEmployeesViewModelAsync()
    {
        var branchNameById = await _context.Branches.ToDictionaryAsync(b => b.Id, b => b.Name);

        var users = await _userManager.Users.OrderBy(u => u.FullName).ToListAsync();

        var rows = new List<EmployeeRow>();
        foreach (var user in users)
        {
            var roles = await _userManager.GetRolesAsync(user);
            rows.Add(new EmployeeRow
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email ?? string.Empty,
                Role = roles.FirstOrDefault() ?? string.Empty,
                IsActive = user.IsActive,
                ManagedBranchName = user.ManagedBranchId.HasValue && branchNameById.TryGetValue(user.ManagedBranchId.Value, out var name)
                    ? name
                    : null
            });
        }

        return new EmployeesViewModel
        {
            Employees = rows,
            RoleOptions = Enum.GetNames<UserRole>().ToList()
        };
    }
}
