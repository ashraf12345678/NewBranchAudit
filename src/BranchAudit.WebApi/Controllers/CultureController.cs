using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-09-27: UI language switch (header button in _Layout) — stores the choice in a cookie read
/// by UiLanguage.UseUiLanguage. Anonymous on purpose so the login page can be switched too.
/// </summary>
[AllowAnonymous]
public class CultureController : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Set(string lang, string? returnUrl)
    {
        if (UiLanguage.IsSupported(lang))
        {
            Response.Cookies.Append(UiLanguage.CookieName, lang, new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1),
                IsEssential = true,
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps
            });
        }

        // LocalRedirect only — never bounce to an external URL taken from the form.
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Home");
    }
}
