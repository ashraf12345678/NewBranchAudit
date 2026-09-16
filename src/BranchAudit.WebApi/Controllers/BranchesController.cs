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
/// Resource: Branches. Was QualityManagerController.Branches/CreateBranch.
///
/// 2026-09-15: Create() also offers assigning a branch manager to the new branch. The manager
/// relationship is the pre-existing ApplicationUser.ManagedBranchId (not a new FK on Branch —
/// see ApplicationUserConfiguration) — this controller just populates it for the user picked
/// on this form. Only BranchManager-role users who aren't already managing a branch are offered,
/// so this form can only ever assign a manager, never silently steal one from another branch.
///
/// 2026-09-15 (later same day): Edit()/Update() close the gap flagged in CLAUDE.md —
/// branch name/code/address/city can now be changed, and the manager can be reassigned or
/// unassigned after the fact. The dropdown here offers unassigned BranchManager-role users
/// plus whoever currently manages this branch; picking someone new frees the previous
/// manager's ManagedBranchId automatically, following the same diff-and-update approach as
/// SupervisorsController.EditBranches/UpdateBranches.
/// </summary>
[Authorize(Policy = Policies.ManageBranches)]
public class BranchesController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public BranchesController(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var vm = await LoadBranchesViewModelAsync();
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string? code, string? address, string? city, string? managerUserId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            var vm = await LoadBranchesViewModelAsync();
            vm.ErrorMessages.Add("اسم الفرع مطلوب.");
            return View(nameof(Index), vm);
        }

        // لو تم اختيار مدير فرع من القائمة، تأكد إنه فعلاً بدور BranchManager ومش مربوط بفرع تاني
        ApplicationUser? manager = null;
        if (!string.IsNullOrWhiteSpace(managerUserId))
        {
            manager = await _userManager.FindByIdAsync(managerUserId);
            var isValidManager = manager is not null
                && !manager.ManagedBranchId.HasValue
                && await _userManager.IsInRoleAsync(manager, nameof(UserRole.BranchManager));

            if (!isValidManager)
            {
                var vm = await LoadBranchesViewModelAsync();
                vm.ErrorMessages.Add("مدير الفرع المحدد غير صالح أو مرتبط بفرع آخر بالفعل.");
                return View(nameof(Index), vm);
            }
        }

        var branch = new Branch
        {
            Name = name.Trim(),
            Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
            Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim(),
            City = string.IsNullOrWhiteSpace(city) ? null : city.Trim(),
            IsActive = true
        };

        _context.Branches.Add(branch);
        await _context.SaveChangesAsync(CancellationToken.None);

        // اربط مدير الفرع المختار (لو فيه) بالفرع اللي اتعمل دلوقتي — لازم بعد الحفظ عشان نعرف Branch.Id
        if (manager is not null)
        {
            manager.ManagedBranchId = branch.Id;
            await _userManager.UpdateAsync(manager);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id);
        if (branch is null)
            return NotFound();

        var vm = await LoadBranchEditViewModelAsync(branch);
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, string name, string? code, string? address, string? city, string? managerUserId)
    {
        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id);
        if (branch is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(name))
        {
            var vm = await LoadBranchEditViewModelAsync(branch);
            vm.ErrorMessages.Add("اسم الفرع مطلوب.");
            return View(nameof(Edit), vm);
        }

        // مدير الفرع الحالي (لو موجود) — نفس ApplicationUser.ManagedBranchId المستخدم في Create
        var currentManager = await _userManager.Users.FirstOrDefaultAsync(u => u.ManagedBranchId == branch.Id);

        var managerIdProvided = !string.IsNullOrWhiteSpace(managerUserId);
        ApplicationUser? newManager = null;

        // لو الاختيار اتغير عن المدير الحالي، تحقق إن المدير الجديد فعلاً بدور BranchManager
        // ومش مربوط بفرع تاني (السماح له فقط لو مش مرتبط بأي فرع، أو مرتبط بنفس الفرع ده أصلاً)
        if (managerIdProvided && managerUserId != currentManager?.Id)
        {
            newManager = await _userManager.FindByIdAsync(managerUserId!);
            var isValidManager = newManager is not null
                && await _userManager.IsInRoleAsync(newManager, nameof(UserRole.BranchManager))
                && (!newManager.ManagedBranchId.HasValue || newManager.ManagedBranchId == branch.Id);

            if (!isValidManager)
            {
                var vm = await LoadBranchEditViewModelAsync(branch);
                vm.ErrorMessages.Add("مدير الفرع المحدد غير صالح أو مرتبط بفرع آخر بالفعل.");
                return View(nameof(Edit), vm);
            }
        }

        branch.Name = name.Trim();
        branch.Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        branch.Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        branch.City = string.IsNullOrWhiteSpace(city) ? null : city.Trim();

        if (!managerIdProvided)
        {
            // تم اختيار "بدون مدير" — افصل المدير الحالي لو موجود
            if (currentManager is not null)
            {
                currentManager.ManagedBranchId = null;
                await _userManager.UpdateAsync(currentManager);
            }
        }
        else if (newManager is not null)
        {
            // اتغير المدير: افصل القديم واربط الجديد
            if (currentManager is not null && currentManager.Id != newManager.Id)
            {
                currentManager.ManagedBranchId = null;
                await _userManager.UpdateAsync(currentManager);
            }

            newManager.ManagedBranchId = branch.Id;
            await _userManager.UpdateAsync(newManager);
        }
        // لو managerIdProvided صح وnewManager null، يبقى المدير المختار هو نفسه الحالي — مفيش تغيير مطلوب

        await _context.SaveChangesAsync(CancellationToken.None);
        return RedirectToAction(nameof(Index));
    }

    private async Task<BranchesViewModel> LoadBranchesViewModelAsync()
    {
        var branches = await _context.Branches.OrderBy(b => b.Name).ToListAsync();

        var branchManagers = await _userManager.GetUsersInRoleAsync(nameof(UserRole.BranchManager));
        var managerNameByBranchId = branchManagers
            .Where(u => u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First().FullName);

        return new BranchesViewModel
        {
            Branches = branches.Select(b => new BranchListRow
            {
                Id = b.Id,
                Name = b.Name,
                Code = b.Code,
                Address = b.Address,
                City = b.City,
                IsActive = b.IsActive,
                ManagerName = managerNameByBranchId.TryGetValue(b.Id, out var name) ? name : null
            }).ToList(),
            AvailableManagers = branchManagers
                .Where(u => !u.ManagedBranchId.HasValue)
                .OrderBy(u => u.FullName)
                .Select(u => new AvailableManagerOption { Id = u.Id, FullName = u.FullName })
                .ToList()
        };
    }

    private async Task<BranchEditViewModel> LoadBranchEditViewModelAsync(Branch branch)
    {
        var branchManagers = await _userManager.GetUsersInRoleAsync(nameof(UserRole.BranchManager));
        var currentManager = branchManagers.FirstOrDefault(u => u.ManagedBranchId == branch.Id);

        return new BranchEditViewModel
        {
            BranchId = branch.Id,
            Name = branch.Name,
            Code = branch.Code,
            Address = branch.Address,
            City = branch.City,
            CurrentManagerUserId = currentManager?.Id,
            // مديرو الفروع غير المرتبطين بفرع، بالإضافة لمدير هذا الفرع الحالي (عشان يفضل ظاهر في القائمة)
            AvailableManagers = branchManagers
                .Where(u => !u.ManagedBranchId.HasValue || u.ManagedBranchId == branch.Id)
                .OrderBy(u => u.FullName)
                .Select(u => new AvailableManagerOption { Id = u.Id, FullName = u.FullName })
                .ToList()
        };
    }
}
