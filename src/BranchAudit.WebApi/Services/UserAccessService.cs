using System.Text;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-02: password onboarding without email — an admin gives a user access either with an
/// invite / reset link (Account/SetPassword) or a temporary password (forced change on first login),
/// then hands it over by copy or WhatsApp (the result modal on Employees/Index).
///
/// Links are Identity password-reset tokens: valid 3 days (DataProtectionTokenProviderOptions in
/// Infrastructure/DependencyInjection) and single-use, because they're bound to the security stamp,
/// which changes as soon as the password is set. Every invite / reset / unlock is logged (who, for
/// whom, when) — never the token or the password.
/// </summary>
public interface IUserAccessService
{
    /// <summary>
    /// New invite / reset link. <paramref name="invalidatePrevious"/> rotates the security stamp first,
    /// which kills any earlier link and (on the next stamp validation) any signed-in session.
    /// </summary>
    Task<AccessResultModel> CreateLinkAsync(ApplicationUser user, string actorUserId, bool invalidatePrevious, bool isNewAccount);

    /// <summary>Admin reset to a temporary password on an existing account (MustChangePassword = true).</summary>
    Task<(IdentityResult Result, AccessResultModel? Access)> ResetToTemporaryPasswordAsync(ApplicationUser user, string password, string actorUserId);

    /// <summary>Result modal for an account just created with a temporary password.</summary>
    Task<AccessResultModel> TemporaryPasswordCreatedAsync(ApplicationUser user, string password, string actorUserId);

    Task UnlockAsync(ApplicationUser user, string actorUserId);
}

public class UserAccessService : IUserAccessService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ICompanyLogoService _companySettings;
    private readonly IConfiguration _configuration;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<UserAccessService> _logger;

    public UserAccessService(
        UserManager<ApplicationUser> userManager,
        ICompanyLogoService companySettings,
        IConfiguration configuration,
        IHttpContextAccessor httpContextAccessor,
        ILogger<UserAccessService> logger)
    {
        _userManager = userManager;
        _companySettings = companySettings;
        _configuration = configuration;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    public async Task<AccessResultModel> CreateLinkAsync(ApplicationUser user, string actorUserId, bool invalidatePrevious, bool isNewAccount)
    {
        if (invalidatePrevious)
            await _userManager.UpdateSecurityStampAsync(user);

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = $"{PublicBaseUrl()}/Account/SetPassword?uid={Uri.EscapeDataString(user.Id)}&token={encoded}";

        user.InviteCreatedAt = DateTime.UtcNow;
        user.InviteCreatedByUserId = actorUserId;
        await _userManager.UpdateAsync(user);

        // حساب لسه ما عملش كلمة سر = دعوة (حتى لو اتبعتت تاني)؛ غير كده = رابط إعادة تعيين.
        var isInvite = isNewAccount || !await _userManager.HasPasswordAsync(user);
        _logger.LogInformation(
            "Password {LinkKind} link created for user {TargetUserId} ({TargetEmail}) by {ActorUserId} at {AtUtc:o}",
            isInvite ? "invite" : "reset", user.Id, user.Email, actorUserId, DateTime.UtcNow);

        var greeting = FirstName(user.FullName);
        var company = await CompanyPartAsync();
        var message = isInvite
            ? UiText.T("أهلًا يا {0} 👋 اتعملك حساب على رقيب{1}. اعمل كلمة السر بتاعتك من الرابط ده (صالح 3 أيام): {2}", greeting, company, link)
            : UiText.T("أهلًا يا {0} 👋 ده رابط حسابك على رقيب{1}. اعمل كلمة سر جديدة من الرابط ده (صالح 3 أيام): {2}", greeting, company, link);

        return new AccessResultModel
        {
            Kind = isInvite ? AccessResultKind.Invite : AccessResultKind.ResetLink,
            Title = isNewAccount ? UiText.T("تم إنشاء الحساب ✅") : UiText.T("تم إنشاء رابط جديد ✅"),
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            Link = link,
            Message = message,
            WhatsAppUrl = PhoneLinks.WhatsApp(user.PhoneNumber, message)
        };
    }

    public async Task<(IdentityResult Result, AccessResultModel? Access)> ResetToTemporaryPasswordAsync(ApplicationUser user, string password, string actorUserId)
    {
        // Reset token + ResetPasswordAsync runs the same password validators as CreateAsync, works
        // whether or not the account already has a password, and rotates the security stamp (so any
        // open invite link and signed-in session stop working).
        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var result = await _userManager.ResetPasswordAsync(user, token, password);
        if (!result.Succeeded)
            return (result, null);

        user.MustChangePassword = true;
        await _userManager.UpdateAsync(user);

        _logger.LogInformation(
            "Temporary password set for user {TargetUserId} ({TargetEmail}) by {ActorUserId} at {AtUtc:o}",
            user.Id, user.Email, actorUserId, DateTime.UtcNow);

        return (result, await TemporaryPasswordResultAsync(user, password, isNewAccount: false));
    }

    public async Task<AccessResultModel> TemporaryPasswordCreatedAsync(ApplicationUser user, string password, string actorUserId)
    {
        _logger.LogInformation(
            "Account {TargetUserId} ({TargetEmail}) created with a temporary password by {ActorUserId} at {AtUtc:o}",
            user.Id, user.Email, actorUserId, DateTime.UtcNow);
        return await TemporaryPasswordResultAsync(user, password, isNewAccount: true);
    }

    public async Task UnlockAsync(ApplicationUser user, string actorUserId)
    {
        await _userManager.SetLockoutEndDateAsync(user, null);
        await _userManager.ResetAccessFailedCountAsync(user);
        _logger.LogInformation(
            "User {TargetUserId} ({TargetEmail}) unlocked by {ActorUserId} at {AtUtc:o}",
            user.Id, user.Email, actorUserId, DateTime.UtcNow);
    }

    private async Task<AccessResultModel> TemporaryPasswordResultAsync(ApplicationUser user, string password, bool isNewAccount)
    {
        var greeting = FirstName(user.FullName);
        var company = await CompanyPartAsync();
        var loginUrl = PublicBaseUrl() + "/Account/Login";
        var email = user.Email ?? string.Empty;
        var message = isNewAccount
            ? UiText.T("أهلًا يا {0} 👋 اتعملك حساب على رقيب{1}. ادخل من {2} بالإيميل {3} وكلمة السر المؤقتة: {4} — هيُطلب منك تغيّرها أول ما تدخل.", greeting, company, loginUrl, email, password)
            : UiText.T("أهلًا يا {0} 👋 اتعملتلك كلمة سر مؤقتة على رقيب{1}. ادخل من {2} بالإيميل {3} وكلمة السر المؤقتة: {4} — هيُطلب منك تغيّرها أول ما تدخل.", greeting, company, loginUrl, email, password);

        return new AccessResultModel
        {
            Kind = AccessResultKind.TempPassword,
            Title = isNewAccount ? UiText.T("تم إنشاء الحساب ✅") : UiText.T("تم تعيين كلمة سر مؤقتة ✅"),
            FullName = user.FullName,
            Email = email,
            Password = password,
            Message = message,
            WhatsAppUrl = PhoneLinks.WhatsApp(user.PhoneNumber, message)
        };
    }

    /// <summary>App:PublicBaseUrl when configured (behind a proxy / for links that must use the public host), else this request's scheme + host.</summary>
    private string PublicBaseUrl()
    {
        var configured = _configuration["App:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim().TrimEnd('/');

        var request = _httpContextAccessor.HttpContext!.Request;
        return $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/');
    }

    /// <summary>" (اسم الشركة)" or empty when CompanySettings.CompanyName isn't set.</summary>
    private async Task<string> CompanyPartAsync()
    {
        var name = await _companySettings.GetCompanyNameAsync();
        return string.IsNullOrWhiteSpace(name) ? string.Empty : $" ({name.Trim()})";
    }

    private static string FirstName(string fullName)
    {
        var first = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return string.IsNullOrEmpty(first) ? fullName : first;
    }
}
