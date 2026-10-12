using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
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
///
/// 2026-10-09 (positions plan, phase 3): an employee = department → POSITION (PositionAssignmentService); the
/// department, manager/branch columns and Identity role follow the position. Older notes below are history.
/// 2026-09-19: Department membership is no longer picked manually — it's derived entirely from
/// role via RoleDepartmentMapping (SetDepartment was removed entirely). See that class's doc
/// comment for the mapping and the reasoning.
/// </summary>
[Authorize(Policy = Policies.ManageEmployees)]
public class EmployeesController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IUserAccessService _access;
    private readonly ILogger<EmployeesController> _logger;
    private readonly PositionAssignmentService _positions;

    public EmployeesController(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IUserAccessService access, ILogger<EmployeesController> logger,
        PositionAssignmentService positions)
    {
        _context = context;
        _userManager = userManager;
        _access = access;
        _logger = logger;
        _positions = positions;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var vm = await LoadEmployeesViewModelAsync();
        return View(vm);
    }

    /// <summary>2026-10-09: «إضافة موظف» is its own page (was an inline form on Index). It posts to the
    /// same Create action with the same field names; validation errors re-render this page, success
    /// still lands on Index with the «تم إنشاء الحساب» modal.</summary>
    [HttpGet]
    public async Task<IActionResult> Create(int? departmentId)
    {
        return View(await LoadCreateViewModelAsync(null, departmentId));
    }

    /// <summary>
    /// 2026-10-02: «طريقة الدخول» — <paramref name="accessMode"/> "invite" (default): the account is
    /// created with no password and the response shows a 3-day single-use Account/SetPassword link;
    /// "temp": created with the typed/generated <paramref name="password"/> and MustChangePassword.
    /// Either way the result modal is rendered straight from this POST (no redirect), so a temporary
    /// password is never stored and can't be shown again.
    /// 2026-10-09 (positions plan, phase 3): the role picker is gone — department → POSITION
    /// (<paramref name="positionId"/>, + <paramref name="replaceManager"/>/<paramref name="previousHolderPositionId"/> when
    /// it is a «مدير القسم» position already held, + <paramref name="branchIds"/> (the «فروعه» branches) for a «فروعه» position). Every rule:
    /// PositionAssignmentService, checked before the account is created.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string fullName, string email, string? phoneNumber, string? accessMode, string? password,
        int? positionId, bool replaceManager, int? previousHolderPositionId, int[]? branchIds)
    {
        var errors = new List<string>();
        var useTempPassword = accessMode == EmployeeAccessMode.TempPassword;
        var actorId = _userManager.GetUserId(User)!;

        if (string.IsNullOrWhiteSpace(fullName))
            errors.Add(UiText.T("الاسم مطلوب."));
        if (string.IsNullOrWhiteSpace(email))
            errors.Add(UiText.T("البريد الإلكتروني مطلوب."));
        if (useTempPassword && string.IsNullOrWhiteSpace(password))
            errors.Add(UiText.T("كلمة السر المؤقتة مطلوبة."));

        var choice = new PositionChoice(positionId ?? 0, replaceManager, previousHolderPositionId, branchIds ?? Array.Empty<int>());
        if (positionId is null)
            errors.Add(UiText.T("لازم تختار المسمى الوظيفي."));
        else
            errors.AddRange(await _positions.ValidateAsync(null, choice, actorId));

        var input = new EmployeeCreateInput
        {
            FullName = fullName ?? string.Empty,
            Email = email ?? string.Empty,
            PhoneNumber = phoneNumber,
            AccessMode = useTempPassword ? EmployeeAccessMode.TempPassword : EmployeeAccessMode.Invite
        };

        if (errors.Count > 0)
        {
            var vm = await LoadCreateViewModelAsync(choice);
            vm.ErrorMessages = errors;
            vm.CreateInput = input;
            return View(nameof(Create), vm);
        }

        var user = new ApplicationUser
        {
            UserName = input.Email.Trim(),
            Email = input.Email.Trim(),
            FullName = input.FullName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim(),
            EmailConfirmed = true,
            IsActive = true,
            MustChangePassword = useTempPassword
        };

        // رابط دعوة = حساب من غير كلمة سر خالص لحد ما صاحبه يعملها من الرابط.
        var createResult = useTempPassword
            ? await _userManager.CreateAsync(user, password!)
            : await _userManager.CreateAsync(user);
        if (!createResult.Succeeded)
        {
            var vm = await LoadCreateViewModelAsync(choice);
            vm.ErrorMessages = createResult.Errors.Select(e => e.Description).ToList();
            vm.CreateInput = input;
            return View(nameof(Create), vm);
        }

        // Position, department, manager/branch columns, Identity role — and the previous department manager moved.
        var moved = await _positions.ApplyAsync(user, choice);
        if (moved.Count > 0)
            TempData["ToastSuccess"] = UiText.T("{0} اتنقل لمسماه الجديد.", string.Join("، ", moved));

        var access = useTempPassword
            ? await _access.TemporaryPasswordCreatedAsync(user, password!, actorId)
            : await _access.CreateLinkAsync(user, actorId, invalidatePrevious: false, isNewAccount: true);
        return await AccessResultViewAsync(access);
    }

    /// <summary>
    /// 2026-10-02: «إرسال رابط إعادة تعيين» (Edit) / «إعادة إرسال الدعوة» (list). Rotates the security
    /// stamp first, so the previous link and any signed-in session stop working, then shows the new
    /// link in the result modal. Goes out as an invite when the account never set a password.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendLink(string employeeId)
    {
        var (user, refusal) = await FindResettableUserAsync(employeeId);
        if (refusal is not null)
            return refusal;

        var access = await _access.CreateLinkAsync(user!, _userManager.GetUserId(User)!, invalidatePrevious: true, isNewAccount: false);
        return await AccessResultViewAsync(access);
    }

    /// <summary>2026-10-02: «تعيين كلمة سر مؤقتة» (Edit) — typed or generated, MustChangePassword, shown once.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetTemporaryPassword(string employeeId, string? password)
    {
        var (user, refusal) = await FindResettableUserAsync(employeeId);
        if (refusal is not null)
            return refusal;

        if (string.IsNullOrWhiteSpace(password))
        {
            TempData["ToastError"] = UiText.T("كلمة السر المؤقتة مطلوبة.");
            return RedirectToAction(nameof(Edit), new { employeeId });
        }

        var (result, access) = await _access.ResetToTemporaryPasswordAsync(user!, password, _userManager.GetUserId(User)!);
        if (!result.Succeeded)
        {
            var vm = await BuildEditViewModelAsync(user!, null);
            vm.ErrorMessages = result.Errors.Select(e => e.Description).ToList();
            return View(nameof(Edit), vm);
        }

        return await AccessResultViewAsync(access!);
    }

    /// <summary>2026-10-02: «فك القفل» on the list — clears a lockout (5 wrong passwords → 15 minutes).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlock(string employeeId)
    {
        var (user, refusal) = await FindResettableUserAsync(employeeId, requireActive: false);
        if (refusal is not null)
            return refusal;

        await _access.UnlockAsync(user!, _userManager.GetUserId(User)!);
        TempData["ToastSuccess"] = UiText.T("تم فك قفل حساب {0}.", user!.FullName);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// The target of an admin reset/unlock, or the response to return instead: 404 for an unknown id,
    /// a toast for your own account (use Account/ChangePassword) or — for links/temporary passwords —
    /// an inactive one (its link would be refused anyway).
    /// </summary>
    private async Task<(ApplicationUser? User, IActionResult? Refusal)> FindResettableUserAsync(string employeeId, bool requireActive = true)
    {
        var user = await _userManager.FindByIdAsync(employeeId);
        if (user is null)
            return (null, NotFound());

        if (user.Id == _userManager.GetUserId(User))
        {
            TempData["ToastError"] = UiText.T("مش ممكن تعيد تعيين كلمة السر بتاعتك من هنا — استخدم «تغيير كلمة السر» من قائمة حسابك.");
            return (null, RedirectToAction(nameof(Index)));
        }

        if (requireActive && !user.IsActive)
        {
            TempData["ToastError"] = UiText.T("الحساب ده غير نشط — فعّله الأول.");
            return (null, RedirectToAction(nameof(Index)));
        }

        return (user, null);
    }

    /// <summary>Employees/Index with the result modal open. no-store so Back can't bring a temporary password back from the cache.</summary>
    private async Task<IActionResult> AccessResultViewAsync(AccessResultModel access)
    {
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";
        var vm = await LoadEmployeesViewModelAsync();
        vm.AccessResult = access;
        return View(nameof(Index), vm);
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

    /// <summary>
    /// Edit an existing employee — name / email / phone (2026-09-19), and (2026-10-09, positions plan phase 3) the
    /// department → position change (was the role). Own account and a SystemAdmin show the position locked.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Edit(string employeeId)
    {
        var user = await _userManager.FindByIdAsync(employeeId);
        if (user is null)
            return NotFound();

        return View(await BuildEditViewModelAsync(user, null));
    }

    /// <summary>
    /// Name / email / phone + position. 2026-10-02: passwords are reset with SendLink / SetTemporaryPassword
    /// (separate forms on the Edit page). 2026-10-09: an empty / unchanged positionId keeps the current position.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(string employeeId, string fullName, string email, string? phoneNumber,
        int? positionId, bool replaceManager, int? previousHolderPositionId, int[]? branchIds)
    {
        var user = await _userManager.FindByIdAsync(employeeId);
        if (user is null)
            return NotFound();

        var choice = positionId is int pid ? new PositionChoice(pid, replaceManager, previousHolderPositionId, branchIds ?? Array.Empty<int>()) : null;
        var vm = await BuildEditViewModelAsync(user, choice);
        vm.FullName = fullName;
        vm.Email = email;
        vm.PhoneNumber = phoneNumber;

        if (string.IsNullOrWhiteSpace(fullName))
            vm.ErrorMessages.Add(UiText.T("الاسم مطلوب."));
        if (string.IsNullOrWhiteSpace(email))
            vm.ErrorMessages.Add(UiText.T("البريد الإلكتروني مطلوب."));

        // The position (and its «فروعه» branches) change only when posted and different; a locked picker posts nothing.
        var positionChanges = choice is not null && vm.PositionPicker.LockedReason is null
            && (choice.PositionId != user.PositionId || !(await _context.UserBranches.Where(x => x.UserId == user.Id).Select(x => x.BranchId).ToListAsync())
                    .ToHashSet().SetEquals(choice.BranchIds.Where(id => id != user.ManagedBranchId)));
        if (positionChanges)
            vm.ErrorMessages.AddRange(await _positions.ValidateAsync(user, choice!, _userManager.GetUserId(User)!));

        if (vm.ErrorMessages.Count > 0)
            return View(nameof(Edit), vm);

        user.FullName = fullName.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim();

        var trimmedEmail = email.Trim();
        if (!string.Equals(user.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase))
        {
            // SetEmailAsync/SetUserNameAsync بيتحققوا من التكرار وبيحفظوا التغيير لوحدهم (زي
            // CreateAsync وقت الإنشاء) — الإيميل واليوزرنيم فضلوا متزامنين هنا زي Create بالظبط،
            // عشان تسجيل الدخول بالإيميل يفضل شغال.
            var emailResult = await _userManager.SetEmailAsync(user, trimmedEmail);
            if (!emailResult.Succeeded)
            {
                vm.ErrorMessages = emailResult.Errors.Select(e => e.Description).ToList();
                return View(nameof(Edit), vm);
            }

            var usernameResult = await _userManager.SetUserNameAsync(user, trimmedEmail);
            if (!usernameResult.Succeeded)
            {
                vm.ErrorMessages = usernameResult.Errors.Select(e => e.Description).ToList();
                return View(nameof(Edit), vm);
            }
        }

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            vm.ErrorMessages = updateResult.Errors.Select(e => e.Description).ToList();
            return View(nameof(Edit), vm);
        }

        TempData["ToastSuccess"] = UiText.T("تم تعديل بيانات الموظف بنجاح.");
        if (positionChanges)
        {
            var previousPositionId = user.PositionId;
            var moved = await _positions.ApplyAsync(user, choice!);
            _logger.LogInformation(
                "Position of user {TargetUserId} ({TargetEmail}) changed from {OldPosition} to {NewPosition} by {ActorUserId} at {AtUtc:o}",
                user.Id, user.Email, previousPositionId, choice!.PositionId, _userManager.GetUserId(User), DateTime.UtcNow);
            if (moved.Count > 0)
                TempData["ToastSuccess"] = UiText.T("تم تعديل بيانات الموظف بنجاح.") + " " + UiText.T("{0} اتنقل لمسماه الجديد.", string.Join("، ", moved));
        }
        return RedirectToAction(nameof(Index));
    }

    private async Task<EmployeeEditViewModel> BuildEditViewModelAsync(ApplicationUser user, PositionChoice? posted)
    {
        var isSelf = user.Id == _userManager.GetUserId(User);
        var isSystemAdmin = await _userManager.IsInRoleAsync(user, nameof(UserRole.SystemAdmin));
        var managedBranchName = user.ManagedBranchId.HasValue
            ? await _context.Branches.Where(b => b.Id == user.ManagedBranchId.Value)
                .Select(b => UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name).FirstOrDefaultAsync()
            : null;

        // The same blocks PositionAssignmentService enforces on save, shown up front as a locked card.
        string? lockedReason = isSelf ? UiText.T("مش ممكن تغيّر المسمى الوظيفي بتاعك إنت.")
            : isSystemAdmin ? UiText.T("مسمى «مسؤول النظام» مش بيتدي ولا بيتشال من هنا.")
            : null;

        return new EmployeeEditViewModel
        {
            EmployeeId = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            IsSelf = isSelf,
            HasPassword = await _userManager.HasPasswordAsync(user),
            PasswordRules = PasswordRules.From(_userManager.Options.Password),
            PositionName = await PositionLabels.ForUserAsync(_context, _userManager, user),
            PositionPicker = await _positions.BuildPickerAsync(user, posted, 2, lockedReason),
            IsActive = user.IsActive,
            MustChangePassword = user.MustChangePassword,
            IsLockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow,
            ManagedBranchName = managedBranchName,
            DepartmentName = user.DepartmentId.HasValue
                ? await _context.Departments.Where(d => d.Id == user.DepartmentId.Value)
                    .Select(d => UiLanguage.IsEnglish && d.NameEn != null ? d.NameEn : d.Name).FirstOrDefaultAsync()
                : null
        };
    }

    /// <summary>2026-10-09 (positions plan, phase 3): the «إضافة موظف» page — basic data → department → position
    /// (PositionAssignmentService.BuildPickerAsync) → first sign-in. No employee list.</summary>
    private async Task<EmployeesViewModel> LoadCreateViewModelAsync(PositionChoice? posted = null, int? departmentId = null)
    {
        var picker = await _positions.BuildPickerAsync(null, posted, 2, null);
        // «إضافة موظف للقسم» on the Departments page preselects that department's first position.
        if (posted is null && departmentId is int d)
            picker.SelectedPositionId = picker.Positions.Where(p => p.DepartmentId == d && !p.IsManager).Select(p => (int?)p.Id).FirstOrDefault()
                                        ?? picker.Positions.Where(p => p.DepartmentId == d).Select(p => (int?)p.Id).FirstOrDefault();
        return new EmployeesViewModel
        {
            PasswordRules = PasswordRules.From(_userManager.Options.Password),
            PositionPicker = picker
        };
    }

    private async Task<EmployeesViewModel> LoadEmployeesViewModelAsync()
    {
        var currentUserId = _userManager.GetUserId(User);
        var now = DateTimeOffset.UtcNow;
        var branchNameById = await _context.Branches.ToDictionaryAsync(b => b.Id, b => UiLanguage.Pick(b.Name, b.NameEn));
        // كل الأقسام (مش بس النشطة) — عشان اسم القسم يفضل ظاهر لموظف قديم حتى لو القسم اتعطّل،
        // بما إن ده بقى عرض للقراءة بس دلوقتي مفيش سبب نخفيه.
        var departmentNameById = await _context.Departments.ToDictionaryAsync(d => d.Id, d => UiLanguage.Pick(d.Name, d.NameEn));

        var positionNameById = await _context.Positions.ToDictionaryAsync(p => p.Id, p => UiLanguage.Pick(p.Name, p.NameEn)); // 2026-10-09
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
                PhoneNumber = user.PhoneNumber,
                Role = roles.FirstOrDefault() ?? string.Empty,
                PositionName = user.PositionId is int pid && positionNameById.TryGetValue(pid, out var positionName) ? positionName : null,
                IsActive = user.IsActive,
                ManagedBranchName = user.ManagedBranchId.HasValue && branchNameById.TryGetValue(user.ManagedBranchId.Value, out var name)
                    ? name
                    : null,
                DepartmentId = user.DepartmentId,
                DepartmentName = user.DepartmentId.HasValue && departmentNameById.TryGetValue(user.DepartmentId.Value, out var deptName)
                    ? deptName
                    : null,
                // 2026-10-02: access status badges.
                IsNotActivated = user.PasswordHash is null,
                MustChangePassword = user.MustChangePassword,
                IsLockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > now,
                IsSelf = user.Id == currentUserId
            });
        }

        return new EmployeesViewModel
        {
            Employees = rows,
            PasswordRules = PasswordRules.From(_userManager.Options.Password)
        };
    }
}
