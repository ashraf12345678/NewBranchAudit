using System.ComponentModel.DataAnnotations;

namespace BranchAudit.WebApi.Models;

public class LoginViewModel
{
    // 2026-09-27: messages are localizer keys (AddDataAnnotationsLocalization → SharedResource).
    [Required(ErrorMessage = "البريد الإلكتروني مطلوب.")]
    [EmailAddress(ErrorMessage = "صيغة البريد الإلكتروني غير صحيحة.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة.")]
    public string Password { get; set; } = string.Empty;
}

/// <summary>
/// 2026-10-02: Account/SetPassword — the invite / reset link page. Uid + Token come from the link
/// (Token still Base64Url-encoded) and are posted back as hidden fields.
/// </summary>
public class SetPasswordViewModel
{
    public string Uid { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة.")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "تأكيد كلمة المرور مطلوب.")]
    [Compare(nameof(NewPassword), ErrorMessage = "كلمة المرور الجديدة وتأكيدها غير متطابقين.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    /// <summary>Display only (greeting) — filled from the user, never bound from the form.</summary>
    public string FullName { get; set; } = string.Empty;

    public IReadOnlyList<BranchAudit.WebApi.Services.PasswordRules.Rule> PasswordRules { get; set; } = Array.Empty<BranchAudit.WebApi.Services.PasswordRules.Rule>();
}

/// <summary>2026-10-02: Account/ChangePassword — voluntary (user menu) or forced (temporary password).</summary>
public class ChangePasswordViewModel
{
    [Required(ErrorMessage = "كلمة السر الحالية مطلوبة.")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "كلمة المرور مطلوبة.")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "تأكيد كلمة المرور مطلوب.")]
    [Compare(nameof(NewPassword), ErrorMessage = "كلمة المرور الجديدة وتأكيدها غير متطابقين.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    /// <summary>MustChangePassword — hides «إلغاء» and shows the "change it before you continue" notice.</summary>
    public bool IsForced { get; set; }

    public IReadOnlyList<BranchAudit.WebApi.Services.PasswordRules.Rule> PasswordRules { get; set; } = Array.Empty<BranchAudit.WebApi.Services.PasswordRules.Rule>();
}

/// <summary>
/// 2026-10-02: Views/Shared/_PasswordFields — a password input with show/hide, the live rules
/// checklist, and optionally a confirm field and/or a «توليد» (generate) button. Behaviour lives in
/// wwwroot/js/password-fields.js.
/// </summary>
public record PasswordFieldsModel(
    string Name,
    string Label,
    IReadOnlyList<BranchAudit.WebApi.Services.PasswordRules.Rule> Rules,
    string? ConfirmName = null,
    bool Generate = false,
    string? Id = null);
