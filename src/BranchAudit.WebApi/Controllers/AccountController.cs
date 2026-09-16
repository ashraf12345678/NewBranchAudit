using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;

    public AccountController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager)
    {
        _signInManager = signInManager;
        _userManager = userManager;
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
            ModelState.AddModelError(string.Empty, "بيانات الدخول غير صحيحة.");
            return View(input);
        }

        var result = await _signInManager.PasswordSignInAsync(user, input.Password, isPersistent: true, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, "بيانات الدخول غير صحيحة.");
            return View(input);
        }

        var roles = await _userManager.GetRolesAsync(user);

        // بعد الدمج في كنترولرز حسب المورد (Resource-oriented) بدل الدور (Role-based):
        // كل دور بيهبط على أول شاشة منطقية ليه في الكنترولر المناسب.
        // 2026-09-15، لاحقًا في نفس اليوم: BranchManager بقى بينزل على لوحة تحكم فرعه
        // (Dashboard/BranchHome) بدل قائمة التذاكر مباشرة — التذاكر لسه متاحة من الـ sidebar.
        if (roles.Contains(nameof(UserRole.Supervisor)))
            return RedirectToAction("SelectBranch", "Visits");
        if (roles.Contains(nameof(UserRole.BranchManager)))
            return RedirectToAction("BranchHome", "Dashboard");
        if (roles.Contains(nameof(UserRole.QualityManager)))
            return RedirectToAction("Index", "Dashboard");

        return RedirectToAction("Index", "Home");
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
}
