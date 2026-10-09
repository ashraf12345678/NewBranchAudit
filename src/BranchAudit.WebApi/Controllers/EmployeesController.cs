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

    /// <summary>2026-10-09: roles that can be given from the Employees screens. SystemAdmin is left out
    /// on purpose — the owner grants and removes it only directly in the database (AspNetUserRoles).
    /// Enforced in Create and Update (RoleChangeRefusalAsync), not just hidden.</summary>
    private static readonly string[] AssignableRoles =
        Enum.GetNames<UserRole>().Where(r => r != nameof(UserRole.SystemAdmin)).ToArray();

    private static bool IsAssignable(UserRole role) => role != UserRole.SystemAdmin;

    private static string SystemAdminDbOnlyMessage => UiText.T("دور «مسؤول النظام» مش بيتدي ولا بيتشال من هنا.");

    public EmployeesController(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IUserAccessService access, ILogger<EmployeesController> logger)
    {
        _context = context;
        _userManager = userManager;
        _access = access;
        _logger = logger;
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
    public async Task<IActionResult> Create()
    {
        return View(await LoadCreateViewModelAsync());
    }

    /// <summary>
    /// 2026-10-02: «طريقة الدخول» — <paramref name="accessMode"/> "invite" (default): the account is
    /// created with no password and the response shows a 3-day single-use Account/SetPassword link;
    /// "temp": created with the typed/generated <paramref name="password"/> and MustChangePassword.
    /// Either way the result modal is rendered straight from this POST (no redirect), so a temporary
    /// password is never stored and can't be shown again.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string fullName, string email, string role, string? phoneNumber, string? accessMode, string? password)
    {
        var errors = new List<string>();
        var useTempPassword = accessMode == EmployeeAccessMode.TempPassword;

        if (string.IsNullOrWhiteSpace(fullName))
            errors.Add(UiText.T("الاسم مطلوب."));
        if (string.IsNullOrWhiteSpace(email))
            errors.Add(UiText.T("البريد الإلكتروني مطلوب."));
        if (useTempPassword && string.IsNullOrWhiteSpace(password))
            errors.Add(UiText.T("كلمة السر المؤقتة مطلوبة."));

        if (!Enum.TryParse<UserRole>(role, out var parsedRole))
            errors.Add(UiText.T("الدور المحدد غير صالح."));
        else if (!IsAssignable(parsedRole))
            errors.Add(SystemAdminDbOnlyMessage);

        var input = new EmployeeCreateInput
        {
            FullName = fullName ?? string.Empty,
            Email = email ?? string.Empty,
            PhoneNumber = phoneNumber,
            Role = role ?? string.Empty,
            AccessMode = useTempPassword ? EmployeeAccessMode.TempPassword : EmployeeAccessMode.Invite
        };

        if (errors.Count > 0)
        {
            var vm = await LoadCreateViewModelAsync();
            vm.ErrorMessages = errors;
            vm.CreateInput = input;
            return View(nameof(Create), vm);
        }

        // 2026-09-19: القسم بقى بيتحدد تلقائيًا حسب الدور — مفيش اختيار يدوي، انظر
        // RoleDepartmentMapping. لازم يتحسب قبل CreateAsync عشان ندي الـ DepartmentId في نفس
        // الإنشاء بدل ما نعمل UpdateAsync تاني بعده.
        // 2026-10-07: بالعلامة «دور القسم في النظام» مش بالاسم، ومفيش إنشاء قسم تلقائي — لو مفيش قسم
        // معلَّم، الموظف بيتحفظ من غير قسم مع تحذير (مش بنمنع الحفظ).
        var departmentResolution = await RoleDepartmentMapping.ResolveAsync(_context, parsedRole);
        var departmentId = departmentResolution.DepartmentId;

        var user = new ApplicationUser
        {
            UserName = input.Email.Trim(),
            Email = input.Email.Trim(),
            FullName = input.FullName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim(),
            EmailConfirmed = true,
            IsActive = true,
            DepartmentId = departmentId,
            MustChangePassword = useTempPassword
        };

        // رابط دعوة = حساب من غير كلمة سر خالص لحد ما صاحبه يعملها من الرابط.
        var createResult = useTempPassword
            ? await _userManager.CreateAsync(user, password!)
            : await _userManager.CreateAsync(user);
        if (!createResult.Succeeded)
        {
            var vm = await LoadCreateViewModelAsync();
            vm.ErrorMessages = createResult.Errors.Select(e => e.Description).ToList();
            vm.CreateInput = input;
            return View(nameof(Create), vm);
        }

        await _userManager.AddToRoleAsync(user, parsedRole.ToString());

        if (departmentResolution.Missing)
            TempData["ToastError"] = MissingDepartmentWarning(departmentResolution.SystemRole);

        var actorId = _userManager.GetUserId(User)!;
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
            var vm = await BuildEditViewModelAsync(user!);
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
    /// Edit an existing employee's own data — FullName/Email/PhoneNumber (2026-09-19). Role is
    /// deliberately not editable here — no screen anywhere in this app lets an admin reassign a
    /// user's role after creation (matches SupervisorsController/BranchesController's existing
    /// boundary), and doing so would have knock-on effects (ManagedBranchId, ManagedDepartmentId,
    /// SupervisorBranch rows) this pass didn't ask for.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Edit(string employeeId)
    {
        var user = await _userManager.FindByIdAsync(employeeId);
        if (user is null)
            return NotFound();

        return View(await BuildEditViewModelAsync(user));
    }

    /// <summary>
    /// Name / email / phone only. 2026-10-02: the old optional "type a new password" fields are gone —
    /// passwords are now reset with «إرسال رابط إعادة تعيين» (SendLink) or «تعيين كلمة سر مؤقتة»
    /// (SetTemporaryPassword), both separate forms on the Edit page.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(string employeeId, string fullName, string email, string? phoneNumber, string? role)
    {
        var user = await _userManager.FindByIdAsync(employeeId);
        if (user is null)
            return NotFound();

        var vm = await BuildEditViewModelAsync(user);
        var currentRole = vm.Role;
        vm.FullName = fullName;
        vm.Email = email;
        vm.PhoneNumber = phoneNumber;

        if (string.IsNullOrWhiteSpace(fullName))
            vm.ErrorMessages.Add(UiText.T("الاسم مطلوب."));
        if (string.IsNullOrWhiteSpace(email))
            vm.ErrorMessages.Add(UiText.T("البريد الإلكتروني مطلوب."));

        // 2026-10-02: role is editable (it wasn't before). Empty / unchanged = keep the current role.
        UserRole? newRole = null;
        if (!string.IsNullOrEmpty(role) && role != currentRole)
        {
            if (!Enum.TryParse<UserRole>(role, out var parsedRole))
                vm.ErrorMessages.Add(UiText.T("الدور المحدد غير صالح."));
            else if (await RoleChangeRefusalAsync(user, currentRole, parsedRole) is { } refusal)
                vm.ErrorMessages.Add(refusal);
            else
            {
                newRole = parsedRole;
                vm.Role = role;
            }
        }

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

        // القسم بيتحدد من الدور (RoleDepartmentMapping) — فلو الدور اتغيّر القسم بيتغيّر معاه.
        // 2026-10-07: بالعلامة مش بالاسم؛ مفيش قسم معلَّم → من غير قسم + تحذير.
        RoleDepartmentMapping.Resolution? departmentResolution = null;
        if (newRole.HasValue)
        {
            departmentResolution = await RoleDepartmentMapping.ResolveAsync(_context, newRole.Value);
            user.DepartmentId = departmentResolution.Value.DepartmentId;
        }

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            vm.ErrorMessages = updateResult.Errors.Select(e => e.Description).ToList();
            return View(nameof(Edit), vm);
        }

        if (newRole.HasValue)
        {
            var oldRoles = await _userManager.GetRolesAsync(user);
            if (oldRoles.Count > 0)
                await _userManager.RemoveFromRolesAsync(user, oldRoles);
            await _userManager.AddToRoleAsync(user, newRole.Value.ToString());
            // The role lives in the auth cookie — a new stamp signs any open session out (within the
            // 5-minute validation interval) so the user comes back with the new role's permissions.
            await _userManager.UpdateSecurityStampAsync(user);
            _logger.LogInformation(
                "Role of user {TargetUserId} ({TargetEmail}) changed from {OldRole} to {NewRole} by {ActorUserId} at {AtUtc:o}",
                user.Id, user.Email, currentRole, newRole.Value, _userManager.GetUserId(User), DateTime.UtcNow);
        }

        TempData["ToastSuccess"] = UiText.T("تم تعديل بيانات الموظف بنجاح.");
        if (departmentResolution is { Missing: true } missing)
            TempData["ToastError"] = MissingDepartmentWarning(missing.SystemRole);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>2026-10-07: saved without a department because no active department carries the role's flag.</summary>
    private static string MissingDepartmentWarning(DepartmentSystemRole systemRole) =>
        UiText.T("تم الحفظ من غير قسم — مفيش قسم نشط محدد كـ«{0}». حدده من شاشة الأقسام («دور القسم في النظام»).",
            UiText.T(RoleDepartmentMapping.LabelAr(systemRole)));

    private async Task<EmployeeEditViewModel> BuildEditViewModelAsync(ApplicationUser user)
    {
        var role = (await _userManager.GetRolesAsync(user)).FirstOrDefault() ?? string.Empty;
        var isSelf = user.Id == _userManager.GetUserId(User);
        var managedBranchName = user.ManagedBranchId.HasValue
            ? await _context.Branches.Where(b => b.Id == user.ManagedBranchId.Value)
                .Select(b => UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name).FirstOrDefaultAsync()
            : null;

        // 2026-10-09: the same blocks RoleChangeRefusalAsync enforces on save, shown up front as a locked card.
        // (The last-active-QualityManager rule is still only checked on save.)
        string? lockedReason = isSelf ? UiText.T("مش ممكن تغيّر الدور بتاعك إنت.")
            : role == nameof(UserRole.SystemAdmin) ? SystemAdminDbOnlyMessage
            : managedBranchName is not null ? UiText.T("الموظف ده مدير فرع «{0}» — عيّن مدير تاني للفرع ده الأول (من شاشة الفروع) وبعدين غيّر دوره.", managedBranchName)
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
            Role = role,
            CurrentRole = role,
            RoleOptions = AssignableRoles.ToList(),
            DepartmentGroups = await BuildDepartmentGroupsAsync(),
            IsActive = user.IsActive,
            MustChangePassword = user.MustChangePassword,
            IsLockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow,
            ManagedBranchName = managedBranchName,
            DepartmentName = user.DepartmentId.HasValue
                ? await _context.Departments.Where(d => d.Id == user.DepartmentId.Value)
                    .Select(d => UiLanguage.IsEnglish && d.NameEn != null ? d.NameEn : d.Name).FirstOrDefaultAsync()
                : null,
            RoleLockedReason = lockedReason
        };
    }

    /// <summary>
    /// 2026-10-02: why the role of <paramref name="user"/> can't become <paramref name="newRole"/>, or
    /// null when it can. Your own role is never editable (no locking yourself out); a branch's
    /// manager has to be replaced on that branch first (every branch must have a manager); the last
    /// active QualityManager can't be demoted (company settings are QualityManager-only).
    /// </summary>
    private async Task<string?> RoleChangeRefusalAsync(ApplicationUser user, string currentRole, UserRole newRole)
    {
        if (user.Id == _userManager.GetUserId(User))
            return UiText.T("مش ممكن تغيّر الدور بتاعك إنت.");

        // 2026-10-09: SystemAdmin is given and taken away only directly in the database — never from here.
        if (!IsAssignable(newRole) || currentRole == nameof(UserRole.SystemAdmin))
            return SystemAdminDbOnlyMessage;

        if (user.ManagedBranchId.HasValue && newRole != UserRole.BranchManager)
        {
            var branch = await _context.Branches
                .Where(b => b.Id == user.ManagedBranchId.Value)
                .Select(b => UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name)
                .FirstOrDefaultAsync();
            return UiText.T("الموظف ده مدير فرع «{0}» — عيّن مدير تاني للفرع ده الأول (من شاشة الفروع) وبعدين غيّر دوره.", branch ?? "-");
        }

        if (currentRole == nameof(UserRole.QualityManager))
        {
            var activeQualityManagers = (await _userManager.GetUsersInRoleAsync(nameof(UserRole.QualityManager))).Count(u => u.IsActive);
            if (activeQualityManagers <= 1)
                return UiText.T("ده آخر مدير جودة نشط في النظام — ضيف مدير جودة تاني الأول.");
        }

        return null;
    }

    /// <summary>2026-10-09: the «إضافة موظف» page — department step first, then that department's roles.
    /// Department ↔ roles is fixed by department type (RoleDepartmentMapping.RolesFor, the same mapping
    /// Create uses to save the department), so the page can never offer a combination the server would
    /// save differently. No employee list.</summary>
    private async Task<EmployeesViewModel> LoadCreateViewModelAsync()
    {
        return new EmployeesViewModel
        {
            RoleOptions = AssignableRoles.ToList(),
            PasswordRules = PasswordRules.From(_userManager.Options.Password),
            DepartmentGroups = await BuildDepartmentGroupsAsync()
        };
    }

    /// <summary>2026-10-09: the department step of Create and Edit — one group per department type with its
    /// assignable roles (RoleDepartmentMapping; SystemAdmin never included).</summary>
    private async Task<List<DepartmentRoleGroup>> BuildDepartmentGroupsAsync()
    {
        var groups = new List<DepartmentRoleGroup>();
        var activeFlagged = await _context.Departments
            .Where(d => d.IsActive && (d.IsQuality || d.IsOperations || d.IsMaintenance))
            .Select(d => new { d.Name, d.NameEn, d.IsQuality, d.IsOperations, d.IsMaintenance })
            .ToListAsync();

        foreach (var (systemRole, icon) in new[]
                 {
                     (DepartmentSystemRole.Quality, "shield-check"),
                     (DepartmentSystemRole.Operations, "activity"),
                     (DepartmentSystemRole.Maintenance, "wrench"),
                     (DepartmentSystemRole.None, "landmark")
                 })
        {
            var roles = systemRole == DepartmentSystemRole.None
                ? Enum.GetValues<UserRole>().Where(r => RoleDepartmentMapping.SystemRoleFor(r) == DepartmentSystemRole.None).ToArray()
                : RoleDepartmentMapping.RolesFor(systemRole);
            var dept = activeFlagged.FirstOrDefault(d => systemRole switch
            {
                DepartmentSystemRole.Quality => d.IsQuality,
                DepartmentSystemRole.Operations => d.IsOperations,
                DepartmentSystemRole.Maintenance => d.IsMaintenance,
                _ => false
            });
            var name = systemRole == DepartmentSystemRole.None
                ? UiText.T("بدون قسم — الإدارة العليا")
                : dept is not null ? UiLanguage.Pick(dept.Name, dept.NameEn) : UiText.T(RoleDepartmentMapping.LabelAr(systemRole));
            var missing = systemRole != DepartmentSystemRole.None && dept is null;
            groups.Add(new DepartmentRoleGroup(systemRole.ToString(), name, icon, missing,
                roles.Where(IsAssignable).Select(r => r.ToString()).ToList()));
        }
        return groups;
    }

    private async Task<EmployeesViewModel> LoadEmployeesViewModelAsync()
    {
        var currentUserId = _userManager.GetUserId(User);
        var now = DateTimeOffset.UtcNow;
        var branchNameById = await _context.Branches.ToDictionaryAsync(b => b.Id, b => UiLanguage.Pick(b.Name, b.NameEn));
        // كل الأقسام (مش بس النشطة) — عشان اسم القسم يفضل ظاهر لموظف قديم حتى لو القسم اتعطّل،
        // بما إن ده بقى عرض للقراءة بس دلوقتي مفيش سبب نخفيه.
        var departmentNameById = await _context.Departments.ToDictionaryAsync(d => d.Id, d => UiLanguage.Pick(d.Name, d.NameEn));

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
            RoleOptions = AssignableRoles.ToList(),
            PasswordRules = PasswordRules.From(_userManager.Options.Password)
        };
    }
}
