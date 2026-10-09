using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-09 — TEMPORARY «إعادة الزيارة» on/off switch (CompanySettings.AllowAuditRevisit). Its own
/// controller (not CompanySettingsController, which is QualityManager-only) because SystemAdmin may
/// toggle it too. No page: the form is the «إعادة الزيارة (مؤقت)» card on Dashboard/Admin. Delete this
/// controller with the feature.
/// </summary>
[Authorize(Policy = Policies.ToggleAuditRevisit)]
public class AuditRevisitSettingsController : Controller
{
    private readonly IApplicationDbContext _context;

    public AuditRevisitSettingsController(IApplicationDbContext context)
    {
        _context = context;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(bool allowAuditRevisit)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var settings = await _context.CompanySettings.FirstOrDefaultAsync();
        if (settings is null)
        {
            settings = new CompanySettings { CreatedBy = userId };
            _context.CompanySettings.Add(settings);
        }

        settings.AllowAuditRevisit = allowAuditRevisit;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedBy = userId;
        await _context.SaveChangesAsync();

        TempData["ToastSuccess"] = allowAuditRevisit
            ? UiText.T("تم تشغيل «إعادة الزيارة» — المشرف يقدر يعدّل زياراته المنفذة.")
            : UiText.T("تم إيقاف «إعادة الزيارة».");
        return RedirectToAction("Admin", "Dashboard");
    }
}
