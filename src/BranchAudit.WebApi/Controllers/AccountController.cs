using System.Text;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using BranchAudit.WebApi.Localization;

namespace BranchAudit.WebApi.Controllers;

public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<AccountController> _logger;

    public AccountController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager, ILogger<AccountController> logger)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _logger = logger;
    }

    [HttpGet]
    public IActionResult Login() => View(new LoginViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel input)
    {
        if (!ModelState.IsValid)
            return View(input);

        var user = await _userManager.FindByEmailAsync(input.Email);
        if (user is null || !user.IsActive)
        {
            ModelState.AddModelError(string.Empty, UiText.T("بيانات الدخول غير صحيحة."));
            return View(input);
        }

        var result = await _signInManager.PasswordSignInAsync(user, input.Password, isPersistent: true, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            // 2026-10-02: 5 wrong passwords → 15 minutes (Identity Lockout options in Infrastructure/DependencyInjection).
            ModelState.AddModelError(string.Empty, UiText.T("تم قفل الحساب مؤقتًا بسبب محاولات دخول خاطئة، جرّب بعد 15 دقيقة"));
            return View(input);
        }
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, UiText.T("بيانات الدخول غير صحيحة."));
            return View(input);
        }

        // 2026-10-02: temporary password → change it first (MustChangePasswordMiddleware enforces it on every later request too).
        if (user.MustChangePassword)
            return RedirectToAction(nameof(ChangePassword));

        return await RedirectToLandingAsync(user);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult AccessDenied() => View();

    /// <summary>
    /// 2026-10-06: keep-alive for long forms (Audits/Create pings it every few minutes and right before
    /// submitting). Any signed-in user; the request itself keeps the session sliding and the app warm.
    /// Returns a fresh antiforgery request token, so a form opened before a key/cookie change can still
    /// post after the user signs in again in another tab. Called with X-Requested-With, so a lost
    /// session answers 401 (cookie auth) / 403 (MustChangePasswordMiddleware) instead of a redirect.
    /// </summary>
    [HttpGet]
    [Authorize]
    public IActionResult KeepAlive([FromServices] IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        Response.Headers.CacheControl = "no-store, no-cache";
        return Json(new { ok = true, token = tokens.RequestToken });
    }

    // ── 2026-10-02: invite / reset link (Employees → «رابط دعوة» / «إرسال رابط إعادة تعيين») ──

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> SetPassword(string? uid, string? token)
    {
        NoReferrer();
        var user = await FindLinkUserAsync(uid, token);
        if (user is null)
            return View("LinkExpired");

        return View(new SetPasswordViewModel
        {
            Uid = uid!,
            Token = token!,
            FullName = user.FullName,
            PasswordRules = PasswordRules.From(_userManager.Options.Password)
        });
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPassword(SetPasswordViewModel input)
    {
        NoReferrer();
        var user = await FindLinkUserAsync(input.Uid, input.Token);
        if (user is null)
            return View("LinkExpired");

        input.FullName = user.FullName;
        input.PasswordRules = PasswordRules.From(_userManager.Options.Password);
        if (!ModelState.IsValid)
            return View(input);

        var result = await _userManager.ResetPasswordAsync(user, DecodeToken(input.Token)!, input.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
                return View("LinkExpired");
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return View(input);
        }

        // الرابط بقى مستخدم (الـ security stamp اتغيّر مع ResetPasswordAsync). صاحب الحساب أثبت إنه
        // صاحبه برابط جديد من الأدمن، فبنفك أي قفل قديم كمان.
        user.PasswordSetAt = DateTime.UtcNow;
        user.MustChangePassword = false;
        await _userManager.UpdateAsync(user);
        await _userManager.SetLockoutEndDateAsync(user, null);
        await _userManager.ResetAccessFailedCountAsync(user);
        _logger.LogInformation("User {UserId} set their password from an invite/reset link at {AtUtc:o}", user.Id, DateTime.UtcNow);

        await _signInManager.SignInAsync(user, isPersistent: true);
        return await RedirectToLandingAsync(user);
    }

    // ── 2026-10-02: change password (user menu, or forced after a temporary password) ──

    [HttpGet]
    [Authorize]
    public async Task<IActionResult> ChangePassword()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        return View(new ChangePasswordViewModel
        {
            IsForced = user.MustChangePassword,
            PasswordRules = PasswordRules.From(_userManager.Options.Password)
        });
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel input)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
            return Challenge();

        input.IsForced = user.MustChangePassword;
        input.PasswordRules = PasswordRules.From(_userManager.Options.Password);
        if (!ModelState.IsValid)
            return View(input);

        var result = await _userManager.ChangePasswordAsync(user, input.CurrentPassword, input.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return View(input);
        }

        user.PasswordSetAt = DateTime.UtcNow;
        user.MustChangePassword = false;
        await _userManager.UpdateAsync(user);
        // New cookie without the MustChangePassword claim (and with the new security stamp).
        await _signInManager.RefreshSignInAsync(user);
        _logger.LogInformation("User {UserId} changed their password at {AtUtc:o}", user.Id, DateTime.UtcNow);

        TempData["ToastSuccess"] = UiText.T("تم تغيير كلمة السر");
        return await RedirectToLandingAsync(user);
    }

    private async Task<IActionResult> RedirectToLandingAsync(ApplicationUser user)
    {
        // 2026-10-09 (positions plan, phase 2): the landing screen comes from the user's permissions
        // (Services/LandingPage, shared with HomeController.Start). The cookie isn't on this request yet,
        // so the principal is built the same way sign-in builds it.
        var principal = await _signInManager.CreateUserPrincipalAsync(user);
        var authorization = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        var (action, controller) = await LandingPage.ForAsync(principal, authorization);
        return RedirectToAction(action, controller);
    }

    /// <summary>
    /// The link's user, or null for anything wrong — unknown id, inactive account, malformed /
    /// expired / already-used token. All of these get the same "link expired" page, so the page never
    /// reveals whether a user id exists.
    /// </summary>
    private async Task<ApplicationUser?> FindLinkUserAsync(string? uid, string? encodedToken)
    {
        var token = DecodeToken(encodedToken);
        if (string.IsNullOrWhiteSpace(uid) || token is null)
            return null;

        var user = await _userManager.FindByIdAsync(uid);
        if (user is null || !user.IsActive)
            return null;

        var valid = await _userManager.VerifyUserTokenAsync(
            user, _userManager.Options.Tokens.PasswordResetTokenProvider, UserManager<ApplicationUser>.ResetPasswordTokenPurpose, token);
        return valid ? user : null;
    }

    private static string? DecodeToken(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded))
            return null;
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>The link page's URL carries the token — don't leak it to anything it loads (CDN scripts/fonts).</summary>
    private void NoReferrer() => Response.Headers["Referrer-Policy"] = "no-referrer";
}
