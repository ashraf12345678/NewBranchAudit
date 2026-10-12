using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

[AllowAnonymous]
public class HomeController : Controller
{
    // 2026-10-01: standalone dark landing page (Layout = null) — public, signed in or not.
    [HttpGet]
    public IActionResult Index() => View();

    // 2026-10-01: "ابدأ الآن" / "دخول المنصة" on the landing page — anonymous → Login,
    // signed in → the same per-role screen Login sends them to (Services/LandingPage — by permission since 2026-10-09).
    [HttpGet]
    public async Task<IActionResult> Start([FromServices] Microsoft.AspNetCore.Authorization.IAuthorizationService authorization)
    {
        if (User.Identity?.IsAuthenticated != true)
            return RedirectToAction("Login", "Account");

        var (action, controller) = await LandingPage.ForAsync(User, authorization);
        return RedirectToAction(action, controller);
    }
}
