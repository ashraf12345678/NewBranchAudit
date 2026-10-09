using System.Security.Claims;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: company-wide settings (2026-09-26) — the report logo and the PDF watermark. No page of its
/// own: the upload forms live in the "شعار الشركة" / "علامة مائية للتقارير" sections of Dashboard/Admin; all actions
/// redirect back there with a toast.
/// </summary>
[Authorize(Policy = Policies.ManageCompanySettings)]
public class CompanySettingsController : Controller
{
    private readonly ICompanyLogoService _logo;

    public CompanySettingsController(ICompanyLogoService logo)
    {
        _logo = logo;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(CompanyLogoService.MaxBytes + 512 * 1024)] // file + form overhead
    public async Task<IActionResult> UploadLogo(IFormFile? logo)
    {
        var error = await _logo.SaveLogoAsync(logo!, User.FindFirstValue(ClaimTypes.NameIdentifier));
        if (error is null)
            TempData["ToastSuccess"] = UiText.T("تم حفظ شعار الشركة، وسيظهر في تقارير الزيارات.");
        else
            TempData["ToastError"] = error;
        return RedirectToAction("Admin", "Dashboard");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveLogo()
    {
        await _logo.RemoveLogoAsync(User.FindFirstValue(ClaimTypes.NameIdentifier));
        TempData["ToastSuccess"] = UiText.T("تم حذف الشعار — ستظهر عبارة \"شعار الشركة\" في التقارير بدلاً منه.");
        return RedirectToAction("Admin", "Dashboard");
    }

    // ── PDF watermark (2026-09-26) ──

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(CompanyLogoService.MaxBytes + 512 * 1024)]
    public async Task<IActionResult> UploadWatermark(IFormFile? watermark)
    {
        var error = await _logo.SaveWatermarkAsync(watermark!, User.FindFirstValue(ClaimTypes.NameIdentifier));
        if (error is null)
            TempData["ToastSuccess"] = UiText.T("تم حفظ العلامة المائية، وستظهر في كل صفحات ملف PDF للتقارير.");
        else
            TempData["ToastError"] = error;
        return RedirectToAction("Admin", "Dashboard");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveWatermark()
    {
        await _logo.RemoveWatermarkAsync(User.FindFirstValue(ClaimTypes.NameIdentifier));
        TempData["ToastSuccess"] = UiText.T("تم حذف العلامة المائية — ملفات PDF هتطلع من غيرها.");
        return RedirectToAction("Admin", "Dashboard");
    }

    /// <summary>Watermark opacity (%) used in the PDF — set from the slider on the Admin hub (2026-09-26).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateWatermarkOpacity(int opacityPercent)
    {
        var saved = await _logo.SetWatermarkOpacityPercentAsync(opacityPercent, User.FindFirstValue(ClaimTypes.NameIdentifier));
        TempData["ToastSuccess"] = UiText.T("تم حفظ نسبة وضوح العلامة المائية: {0}%.", saved);
        return RedirectToAction("Admin", "Dashboard");
    }

    /// <summary>2026-10-02: «إظهار الزيارة القادمة لمدير الفرع» (CompanySettings.ShowNextVisitToBranchManager),
    /// the checkbox on the Admin hub. Off = visits stay a surprise (the default).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateBranchManagerHome(bool showNextVisitToBranchManager)
    {
        await _logo.SetShowNextVisitToBranchManagerAsync(showNextVisitToBranchManager, User.FindFirstValue(ClaimTypes.NameIdentifier));
        TempData["ToastSuccess"] = showNextVisitToBranchManager
            ? UiText.T("مدير الفرع هيشوف ميعاد الزيارة القادمة لفرعه.")
            : UiText.T("الزيارة القادمة مش هتظهر لمدير الفرع (زيارات مفاجئة).");
        return RedirectToAction("Admin", "Dashboard");
    }

    /// <summary>2026-10-02: «اسم الشركة» (CompanySettings.CompanyName) — used in the WhatsApp onboarding messages.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCompanyName(string? companyName)
    {
        await _logo.SetCompanyNameAsync(companyName, User.FindFirstValue(ClaimTypes.NameIdentifier));
        TempData["ToastSuccess"] = UiText.T("تم حفظ اسم الشركة.");
        return RedirectToAction("Admin", "Dashboard");
    }
}
