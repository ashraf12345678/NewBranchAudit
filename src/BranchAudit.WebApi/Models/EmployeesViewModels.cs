using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Models;

// ---- Resource: Employees (EmployeesController). New 2026-09-15 — admin: every AspNetUsers
// row regardless of role, plus a single "create employee" form that assigns one of the three
// UserRole roles. Broader than Supervisors (SupervisorsController), which only manages
// Supervisor-role users and their branch assignments. ----

public class EmployeesViewModel
{
    public List<EmployeeRow> Employees { get; set; } = new();

    /// <summary>UserRole enum names, offered as the role &lt;select&gt; on the "add employee" form.</summary>
    public List<string> RoleOptions { get; set; } = new();

    public List<string> ErrorMessages { get; set; } = new();

    /// <summary>2026-10-02: the live Identity password rules, for the «كلمة سر مؤقتة» field's checklist + «توليد».</summary>
    public IReadOnlyList<BranchAudit.WebApi.Services.PasswordRules.Rule> PasswordRules { get; set; } = Array.Empty<BranchAudit.WebApi.Services.PasswordRules.Rule>();

    /// <summary>
    /// 2026-10-02: set only on the response to a create / reset POST — the «تم إنشاء الحساب ✅» modal.
    /// Rendered straight from the POST (never redirected through TempData), so a temporary password
    /// is never stored anywhere and can't be shown again.
    /// </summary>
    public AccessResultModel? AccessResult { get; set; }

    /// <summary>Values to re-fill the create form with after a validation error (never the password).</summary>
    public EmployeeCreateInput? CreateInput { get; set; }

    /// <summary>2026-10-09 (positions plan, phase 3): the department → position steps (_PositionPicker). Replaces
    /// the role cards (_DepartmentRolePicker, removed) on Create and Edit.</summary>
    public BranchAudit.WebApi.Services.PositionPickerModel PositionPicker { get; set; } = new();
}

/// <summary>2026-10-02: the create form's non-secret fields, echoed back after a validation error.</summary>
public class EmployeeCreateInput
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Role { get; set; } = string.Empty;
    public string AccessMode { get; set; } = EmployeeAccessMode.Invite;
}

/// <summary>2026-10-02: «طريقة الدخول» on the create form.</summary>
public static class EmployeeAccessMode
{
    public const string Invite = "invite";
    public const string TempPassword = "temp";
}

public enum AccessResultKind
{
    /// <summary>New account, invite link (or «إعادة إرسال الدعوة» for an account that never set a password).</summary>
    Invite,
    /// <summary>«إرسال رابط إعادة تعيين» for an account that already has a password.</summary>
    ResetLink,
    /// <summary>A temporary password (on create or as an admin reset). Shown once.</summary>
    TempPassword
}

/// <summary>2026-10-02: what the result modal shows after an invite / reset / temporary password.</summary>
public class AccessResultModel
{
    public AccessResultKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    /// <summary>Invite / reset link (Kind = Invite or ResetLink).</summary>
    public string? Link { get; set; }

    /// <summary>The temporary password (Kind = TempPassword) — only ever in this one response.</summary>
    public string? Password { get; set; }

    /// <summary>The ready message (also what «نسخ» copies for a temporary password).</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>wa.me link with the message, or null when the employee has no usable phone number.</summary>
    public string? WhatsAppUrl { get; set; }
}

public class EmployeeRow
{
    public string Id { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    /// <summary>ApplicationUser.PhoneNumber (2026-09-19) — built into IdentityUser already, this
    /// just exposes it in the Employees UI. Null when never set.</summary>
    public string? PhoneNumber { get; set; }

    /// <summary>2026-10-09: the employee's position («المسمى الوظيفي») name — shown instead of the role.</summary>
    public string? PositionName { get; set; }

    /// <summary>First (only, in practice — this app never assigns more than one role per user) role name.</summary>
    public string Role { get; set; } = string.Empty;

    public bool IsActive { get; set; }

    /// <summary>Set only for BranchManager-role rows: the name of the branch they manage, if assigned.</summary>
    public string? ManagedBranchName { get; set; }

    /// <summary>The department this employee belongs to, if any (ApplicationUser.DepartmentId).
    /// Auto-derived from Role at creation time since 2026-09-19 (see RoleDepartmentMapping) —
    /// read-only here, no UI sets this directly anymore.</summary>
    public int? DepartmentId { get; set; }

    /// <summary>Name of DepartmentId, if set.</summary>
    public string? DepartmentName { get; set; }

    // ── 2026-10-02: account access status badges ──

    /// <summary>
    /// «لم يفعّل الحساب»: created by invite and never set a password. Tested as "has no password
    /// hash" rather than PasswordSetAt == null, because every user created before 2026-10-02 has
    /// PasswordSetAt == null too.
    /// </summary>
    public bool IsNotActivated { get; set; }

    /// <summary>«لازم يغيّر كلمة السر» (ApplicationUser.MustChangePassword).</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>«مقفول مؤقتًا» — LockoutEnd is in the future.</summary>
    public bool IsLockedOut { get; set; }

    /// <summary>The signed-in admin's own row — no admin reset actions (they use Account/ChangePassword).</summary>
    public bool IsSelf { get; set; }

    public string RoleLabel => Role switch
    {
        nameof(UserRole.Supervisor) => UiText.T("مشرف"),
        nameof(UserRole.BranchManager) => UiText.T("مدير فرع"),
        nameof(UserRole.QualityManager) => UiText.T("مدير جودة"),
        // 2026-09-16
        nameof(UserRole.OperationsManager) => UiText.T("مدير التشغيل"),
        nameof(UserRole.MaintenanceManager) => UiText.T("مدير الصيانة"),
        nameof(UserRole.CEO) => UiText.T("الرئيس التنفيذي"),
        // 2026-09-19
        nameof(UserRole.SystemAdmin) => UiText.T("مسؤول النظام"),
        _ => "-"
    };
}

/// <summary>
/// Edit an existing employee's own data (2026-09-19) — FullName/Email/PhoneNumber only. Role is
/// deliberately not editable here (matches this app's existing boundary — no screen anywhere
/// lets an admin reassign a user's role after creation; see EmployeesController's own notes on
/// why). Email changes go through UserManager.SetEmailAsync/SetUserNameAsync (kept in sync, same
/// as Create), not direct property assignment, so duplicate-email/username validation still runs.
/// </summary>
public class EmployeeEditViewModel
{
    public string EmployeeId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public List<string> ErrorMessages { get; set; } = new();

    /// <summary>2026-10-02: editing your own account — the admin reset section is replaced by a link to Account/ChangePassword.</summary>
    public bool IsSelf { get; set; }

    /// <summary>2026-10-02: false = invited, never set a password (the reset link then goes out as an invite).</summary>
    public bool HasPassword { get; set; }

    public IReadOnlyList<BranchAudit.WebApi.Services.PasswordRules.Rule> PasswordRules { get; set; } = Array.Empty<BranchAudit.WebApi.Services.PasswordRules.Rule>();

    /// <summary>2026-10-09 (positions plan, phase 3): the department → position steps (_PositionPicker). Replaces
    /// the role cards (_DepartmentRolePicker, removed) on Create and Edit.</summary>
    public BranchAudit.WebApi.Services.PositionPickerModel PositionPicker { get; set; } = new();

    public bool IsActive { get; set; }
    public bool MustChangePassword { get; set; }
    public bool IsLockedOut { get; set; }
    public string? ManagedBranchName { get; set; }
    public string? DepartmentName { get; set; }

    /// <summary>2026-10-09: the saved position's name (header).</summary>
    public string? PositionName { get; set; }
}
