using Microsoft.AspNetCore.Identity;

namespace BranchAudit.WebApi.Localization;

/// <summary>
/// 2026-10-02: Identity's own error texts are English-only; the ones a user can actually hit on the
/// password / employee screens go through UiText instead (Arabic by default, English from the resx).
/// Anything not overridden keeps Identity's default text. Registered in Program.cs.
/// </summary>
public class LocalizedIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError PasswordMismatch() =>
        new() { Code = nameof(PasswordMismatch), Description = UiText.T("كلمة السر الحالية غير صحيحة.") };

    public override IdentityError InvalidToken() =>
        new() { Code = nameof(InvalidToken), Description = UiText.T("الرابط ده انتهى أو اتستخدم قبل كده — اطلب رابط جديد من مدير النظام.") };

    public override IdentityError PasswordTooShort(int length) =>
        new() { Code = nameof(PasswordTooShort), Description = UiText.T("كلمة السر لازم تكون {0} أحرف على الأقل.", length) };

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        new() { Code = nameof(PasswordRequiresUniqueChars), Description = UiText.T("كلمة السر لازم يكون فيها {0} حروف مختلفة على الأقل.", uniqueChars) };

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        new() { Code = nameof(PasswordRequiresNonAlphanumeric), Description = UiText.T("كلمة السر لازم يكون فيها رمز (زي ! @ # $).") };

    public override IdentityError PasswordRequiresDigit() =>
        new() { Code = nameof(PasswordRequiresDigit), Description = UiText.T("كلمة السر لازم يكون فيها رقم (0-9).") };

    public override IdentityError PasswordRequiresLower() =>
        new() { Code = nameof(PasswordRequiresLower), Description = UiText.T("كلمة السر لازم يكون فيها حرف إنجليزي سمول (a-z).") };

    public override IdentityError PasswordRequiresUpper() =>
        new() { Code = nameof(PasswordRequiresUpper), Description = UiText.T("كلمة السر لازم يكون فيها حرف إنجليزي كابيتال (A-Z).") };

    public override IdentityError DuplicateEmail(string email) =>
        new() { Code = nameof(DuplicateEmail), Description = UiText.T("البريد الإلكتروني {0} مستخدم بالفعل.", email) };

    public override IdentityError DuplicateUserName(string userName) =>
        new() { Code = nameof(DuplicateUserName), Description = UiText.T("البريد الإلكتروني {0} مستخدم بالفعل.", userName) };

    public override IdentityError InvalidEmail(string? email) =>
        new() { Code = nameof(InvalidEmail), Description = UiText.T("صيغة البريد الإلكتروني غير صحيحة.") };
}
