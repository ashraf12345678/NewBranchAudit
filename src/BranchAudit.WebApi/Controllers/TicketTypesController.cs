using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Entities;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: TicketTypes (2026-10-02) — moved out of Questions/Index (which only had "create"
/// via QuestionsController.CreateTicketType). A ticket type is global, not template-scoped.
/// Same policy as Questions/Templates. Soft delete only (IsActive): old tickets and questions keep
/// pointing at the row and must still show its name; an inactive type is just not offered for a
/// NEW ticket (Tickets/Create, TicketsController.Create) or as a question's default type.
/// </summary>
[Authorize(Policy = Policies.ManageTicketTypes)] // 2026-10-09: SystemAdmin only (was ManageTemplates)
public class TicketTypesController : Controller
{
    private readonly IApplicationDbContext _context;

    public TicketTypesController(IApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index() => View(await LoadIndexViewModelAsync());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string name, string? nameEn)
    {
        var error = await ValidateNameAsync(name, null);
        if (error is not null)
            return await IndexWithErrorAsync(error);

        _context.TicketTypes.Add(new TicketType { Name = name.Trim(), NameEn = CleanEn(nameEn) });
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم إضافة نوع التذكرة.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Inline rename (Name + NameEn), same style as the category rename on Questions/Index.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(int id, string name, string? nameEn)
    {
        var type = await _context.TicketTypes.FirstOrDefaultAsync(t => t.Id == id);
        if (type is null)
            return NotFound();

        var error = await ValidateNameAsync(name, id);
        if (error is not null)
            return await IndexWithErrorAsync(error);

        type.Name = name.Trim();
        type.NameEn = CleanEn(nameEn);
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم تعديل نوع التذكرة.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Deactivate / reactivate — never a hard delete (old tickets still show the name).
    /// Questions that already use an inactive type as DefaultTicketTypeId keep it and still open
    /// tickets of that type; it just can't be picked again.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var type = await _context.TicketTypes.FirstOrDefaultAsync(t => t.Id == id);
        if (type is null)
            return NotFound();

        type.IsActive = !type.IsActive;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = type.IsActive ? UiText.T("تم تفعيل نوع التذكرة.") : UiText.T("تم إيقاف نوع التذكرة.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// 2026-10-08: «نوع صيانة» on/off. One type at most (IX_TicketTypes_OneMaintenance) — like the department
    /// flags, turning it on while another type holds it is refused with that type's name. Only affects tickets
    /// created from now on: existing tickets are never re-routed.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleMaintenance(int id)
    {
        var type = await _context.TicketTypes.FirstOrDefaultAsync(t => t.Id == id);
        if (type is null)
            return NotFound();

        if (!type.IsMaintenance)
        {
            var holder = await _context.TicketTypes.FirstOrDefaultAsync(t => t.IsMaintenance && t.Id != id);
            if (holder is not null)
                return await IndexWithErrorAsync(UiText.T("النوع «{0}» محدد بالفعل كنوع صيانة — ألغِ تحديده الأول.",
                    UiLanguage.Pick(holder.Name, holder.NameEn)));
        }

        type.IsMaintenance = !type.IsMaintenance;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = type.IsMaintenance
            ? UiText.T("تم تحديد «{0}» كنوع صيانة — التذاكر الجديدة من النوع ده هتتحول لقسم الصيانة.", UiLanguage.Pick(type.Name, type.NameEn))
            : UiText.T("تم إلغاء تحديد نوع الصيانة.");
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Empty or duplicate (case-insensitive under the DB collation; active or not) → error text.</summary>
    private async Task<string?> ValidateNameAsync(string? name, int? exceptId)
    {
        if (string.IsNullOrWhiteSpace(name))
            return UiText.T("اسم نوع التذكرة مطلوب.");

        var trimmed = name.Trim();
        if (await _context.TicketTypes.AnyAsync(t => t.Name == trimmed && t.Id != exceptId))
            return UiText.T("يوجد نوع تذكرة بنفس الاسم بالفعل.");

        return null;
    }

    private static string? CleanEn(string? nameEn) => string.IsNullOrWhiteSpace(nameEn) ? null : nameEn.Trim();

    private async Task<IActionResult> IndexWithErrorAsync(string error)
    {
        var vm = await LoadIndexViewModelAsync();
        vm.ErrorMessages.Add(error);
        return View(nameof(Index), vm);
    }

    private async Task<TicketTypesIndexViewModel> LoadIndexViewModelAsync() => new()
    {
        Types = await _context.TicketTypes
            .OrderByDescending(t => t.IsActive).ThenBy(t => t.Name)
            .Select(t => new TicketTypeRow
            {
                Id = t.Id,
                Name = t.Name,
                NameEn = t.NameEn,
                IsActive = t.IsActive,
                IsMaintenance = t.IsMaintenance,
                TicketsCount = t.Tickets.Count,
                QuestionsCount = _context.AuditQuestions.Count(q => q.DefaultTicketTypeId == t.Id && q.IsActive)
            })
            .ToListAsync()
    };
}
