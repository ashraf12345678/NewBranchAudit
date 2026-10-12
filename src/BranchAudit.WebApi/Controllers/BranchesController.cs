using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits;
using BranchAudit.WebApi.Localization;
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
///
/// 2026-09-19: policy change — every branch must have a manager. Create() now requires
/// managerUserId (both client-side via the view's `required` select and server-side here);
/// Update() can no longer unassign a branch's manager, only reassign to a different eligible
/// BranchManager — the "-- بدون مدير --" option was removed from the Edit dropdown entirely.
/// Branches that already had no manager before this change (only possible via direct DB edits,
/// since the UI never allowed it before Create existed either) aren't blocked from loading —
/// LoadBranchesViewModelAsync/DashboardController.Admin surface them as a warning instead so a
/// QualityManager can fix them via Edit, which still enforces the "must pick someone" rule.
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
    public async Task<IActionResult> Create(string name, string? nameEn, string? code, string? address, string? city, string? managerUserId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            var vm = await LoadBranchesViewModelAsync();
            vm.ErrorMessages.Add(UiText.T("اسم الفرع مطلوب."));
            return View(nameof(Index), vm);
        }

        // 2026-09-19: مدير الفرع بقى إلزامي — كل فرع لازم يتربط بمدير فرع وقت الإنشاء، مفيش
        // فروع من غير مدير بعد النهاردة (استثناء الفروع القديمة اللي اتعملت قبل القاعدة دي).
        if (string.IsNullOrWhiteSpace(managerUserId))
        {
            var vm = await LoadBranchesViewModelAsync();
            vm.ErrorMessages.Add(UiText.T("مدير الفرع مطلوب — لازم تختار مدير فرع عند إنشاء فرع جديد."));
            return View(nameof(Index), vm);
        }

        // تأكد إن المدير المختار فعلاً بدور BranchManager ومش مربوط بفرع تاني
        var manager = await _userManager.FindByIdAsync(managerUserId);
        var isValidManager = manager is not null
            && !manager.ManagedBranchId.HasValue
            && await PermissionHolders.UserAsync(_context, _userManager, manager, Policies.ViewBranchHome);

        if (!isValidManager)
        {
            var vm = await LoadBranchesViewModelAsync();
            vm.ErrorMessages.Add(UiText.T("مدير الفرع المحدد غير صالح أو مرتبط بفرع آخر بالفعل."));
            return View(nameof(Index), vm);
        }

        var branch = new Branch
        {
            Name = name.Trim(),
            NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim(),
            Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim(),
            Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim(),
            City = string.IsNullOrWhiteSpace(city) ? null : city.Trim(),
            IsActive = true
        };

        _context.Branches.Add(branch);
        await _context.SaveChangesAsync(CancellationToken.None);

        // اربط مدير الفرع المختار بالفرع اللي اتعمل دلوقتي — لازم بعد الحفظ عشان نعرف Branch.Id
        manager!.ManagedBranchId = branch.Id;
        await _userManager.UpdateAsync(manager);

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
    public async Task<IActionResult> Update(int id, string name, string? nameEn, string? code, string? address, string? city, string? managerUserId)
    {
        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id);
        if (branch is null)
            return NotFound();

        if (string.IsNullOrWhiteSpace(name))
        {
            var vm = await LoadBranchEditViewModelAsync(branch);
            vm.ErrorMessages.Add(UiText.T("اسم الفرع مطلوب."));
            return View(nameof(Edit), vm);
        }

        // مدير الفرع الحالي (لو موجود) — نفس ApplicationUser.ManagedBranchId المستخدم في Create
        var currentManager = await _userManager.Users.FirstOrDefaultAsync(u => u.ManagedBranchId == branch.Id);

        // 2026-09-19: مدير الفرع بقى إلزامي هنا كمان — الفرع ممكن يتغيّر مديره لمدير تاني، لكن
        // مينفعش يتفصل بدون بديل (اختيار "بدون مدير" اتشال من الـ view خالص).
        if (string.IsNullOrWhiteSpace(managerUserId))
        {
            var vm = await LoadBranchEditViewModelAsync(branch);
            vm.ErrorMessages.Add(UiText.T("مدير الفرع مطلوب — لا يمكن ترك الفرع بدون مدير."));
            return View(nameof(Edit), vm);
        }

        ApplicationUser? newManager = null;

        // لو الاختيار اتغير عن المدير الحالي، تحقق إن المدير الجديد فعلاً بدور BranchManager
        // ومش مربوط بفرع تاني (السماح له فقط لو مش مرتبط بأي فرع، أو مرتبط بنفس الفرع ده أصلاً)
        if (managerUserId != currentManager?.Id)
        {
            newManager = await _userManager.FindByIdAsync(managerUserId);
            var isValidManager = newManager is not null
                && await PermissionHolders.UserAsync(_context, _userManager, newManager, Policies.ViewBranchHome)
                && (!newManager.ManagedBranchId.HasValue || newManager.ManagedBranchId == branch.Id);

            if (!isValidManager)
            {
                var vm = await LoadBranchEditViewModelAsync(branch);
                vm.ErrorMessages.Add(UiText.T("مدير الفرع المحدد غير صالح أو مرتبط بفرع آخر بالفعل."));
                return View(nameof(Edit), vm);
            }
        }

        branch.Name = name.Trim();
        branch.NameEn = string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();
        branch.Code = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        branch.Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        branch.City = string.IsNullOrWhiteSpace(city) ? null : city.Trim();

        if (newManager is not null)
        {
            // اتغير المدير: افصل القديم (لو موجود) واربط الجديد
            if (currentManager is not null && currentManager.Id != newManager.Id)
            {
                currentManager.ManagedBranchId = null;
                await _userManager.UpdateAsync(currentManager);
            }

            newManager.ManagedBranchId = branch.Id;
            await _userManager.UpdateAsync(newManager);
        }
        // لو newManager null، يبقى المدير المختار هو نفسه الحالي — مفيش تغيير مطلوب في الربط

        await _context.SaveChangesAsync(CancellationToken.None);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>2026-09-19: confirmation page for removing a branch — always shown, with counts of
    /// what's attached to it.</summary>
    [HttpGet]
    public async Task<IActionResult> Delete(int id)
    {
        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id && b.IsActive);
        if (branch is null)
            return NotFound();

        var manager = await _userManager.Users.FirstOrDefaultAsync(u => u.ManagedBranchId == id);

        return View(new BranchDeleteViewModel
        {
            BranchId = id,
            Name = UiLanguage.Pick(branch.Name, branch.NameEn),
            ManagerName = manager?.FullName,
            AuditsCount = await _context.Audits.CountAsync(a => a.BranchId == id),
            OpenTicketsCount = await _context.Tickets.CountAsync(t => t.BranchId == id
                && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected),
            PendingVisitsCount = await _context.Visits.NotCancelled().CountAsync(v => v.BranchId == id && v.AuditId == null && !v.IsCompleted)
        });
    }

    /// <summary>
    /// 2026-09-19: soft delete (IsActive = false), same pattern as questions/templates — audits,
    /// tickets and visits reference Branch by FK (Restrict), so a hard delete would either fail or
    /// wipe history. The branch disappears from the branches list, visit pickers and dashboards
    /// (all already filter IsActive); old audits/tickets keep showing its name. The branch's
    /// manager is released (ManagedBranchId = null) so they can be assigned to another branch —
    /// otherwise they'd stay tied to a dead one and never show up in any manager dropdown.
    /// Pending visits and open tickets are NOT cancelled; the confirmation page reports the counts.
    /// </summary>
    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == id && b.IsActive);
        if (branch is null)
            return NotFound();

        branch.IsActive = false;
        await _context.SaveChangesAsync(CancellationToken.None);

        var manager = await _userManager.Users.FirstOrDefaultAsync(u => u.ManagedBranchId == id);
        if (manager is not null)
        {
            manager.ManagedBranchId = null;
            await _userManager.UpdateAsync(manager);
        }

        TempData["ToastSuccess"] = UiText.T("تم حذف الفرع.");
        return RedirectToAction(nameof(Index));
    }

    private async Task<BranchesViewModel> LoadBranchesViewModelAsync()
    {
        var branches = await _context.Branches.Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync();

        var branchManagers = await PermissionHolders.UsersAsync(_context, _userManager, Policies.ViewBranchHome);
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
                NameEn = b.NameEn,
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
        var branchManagers = await PermissionHolders.UsersAsync(_context, _userManager, Policies.ViewBranchHome);
        var currentManager = branchManagers.FirstOrDefault(u => u.ManagedBranchId == branch.Id);

        return new BranchEditViewModel
        {
            BranchId = branch.Id,
            Name = branch.Name,
            NameEn = branch.NameEn,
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
