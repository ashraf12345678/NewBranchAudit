using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Pos;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-12-01: «إعدادات نقطة البيع» (ManagePosSettings — مدير الجودة): the receipt texts (header, footer, tax number) and
/// the per-branch switch «يستخدم نقطة البيع» (default OFF for every branch; a branch that is OFF keeps the manual
/// «تسجيل الشيفت» flow unchanged). The only writer of PosSettings / PosBranchSettings.
/// </summary>
[Authorize(Policy = Policies.ManagePosSettings)]
public class PosSettingsController : Controller
{
    private readonly IApplicationDbContext _context;

    public PosSettingsController(IApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>The single settings row (null = nothing saved yet). Shared read for the receipt.</summary>
    public static Task<PosSettings?> LoadAsync(IApplicationDbContext context, CancellationToken ct) =>
        context.PosSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct);

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await BuildAsync(null, ct));

    private async Task<PosSettingsViewModel> BuildAsync(PosSettingsInput? input, CancellationToken ct)
    {
        var s = await LoadAsync(_context, ct);
        var on = await _context.PosBranchSettings.AsNoTracking().Where(x => x.UsesPos).Select(x => x.BranchId).ToListAsync(ct);
        var branches = await _context.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.Name)
            .Select(b => new { b.Id, b.Name, b.NameEn }).ToListAsync(ct);
        var chosen = input?.PosBranchIds.ToHashSet() ?? on.ToHashSet();
        return new PosSettingsViewModel
        {
            ReceiptHeader = input is null ? s?.ReceiptHeader : input.ReceiptHeader,
            ReceiptFooter = input is null ? s?.ReceiptFooter : input.ReceiptFooter,
            TaxNumber = input is null ? s?.TaxNumber : input.TaxNumber,
            Branches = branches.Select(b => new PosBranchSwitchRow(b.Id, UiLanguage.Pick(b.Name, b.NameEn), chosen.Contains(b.Id))).ToList()
        };
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(PosSettingsInput input, CancellationToken ct)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        input.ReceiptHeader = Clean(input.ReceiptHeader);
        input.ReceiptFooter = Clean(input.ReceiptFooter);
        input.TaxNumber = Clean(input.TaxNumber);
        var errors = new List<string>();
        if (input.ReceiptHeader?.Length > 300 || input.ReceiptFooter?.Length > 300)
            errors.Add(UiText.T("نص الإيصال أطول من 300 حرف."));
        if (input.TaxNumber?.Length > 30)
            errors.Add(UiText.T("الرقم الضريبي أطول من 30 حرف."));
        var active = await _context.Branches.Where(b => b.IsActive).Select(b => b.Id).ToListAsync(ct);
        if (input.PosBranchIds.Any(id => !active.Contains(id)))
            errors.Add(UiText.T("فرع مش موجود."));
        if (errors.Count > 0)
        {
            var vm = await BuildAsync(input, ct);
            vm.ErrorMessages = errors;
            return View(nameof(Index), vm);
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var now = DateTime.UtcNow;
        var s = await _context.PosSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
        if (s is null)
            _context.PosSettings.Add(s = new PosSettings());
        s.ReceiptHeader = input.ReceiptHeader;
        s.ReceiptFooter = input.ReceiptFooter;
        s.TaxNumber = input.TaxNumber;
        s.UpdatedAt = now;
        s.UpdatedBy = userId;

        var rows = await _context.PosBranchSettings.ToListAsync(ct);
        var wanted = input.PosBranchIds.ToHashSet();
        foreach (var branchId in active)
        {
            var row = rows.FirstOrDefault(r => r.BranchId == branchId);
            var on = wanted.Contains(branchId);
            if (row is null)
            {
                if (on)
                    _context.PosBranchSettings.Add(new PosBranchSetting { BranchId = branchId, UsesPos = true, UpdatedAt = now, UpdatedBy = userId });
            }
            else if (row.UsesPos != on)
            {
                row.UsesPos = on;
                row.UpdatedAt = now;
                row.UpdatedBy = userId;
            }
        }
        await _context.SaveChangesAsync(ct);
        TempData["ToastSuccess"] = UiText.T("تم حفظ إعدادات نقطة البيع.");
        return RedirectToAction(nameof(Index));
    }
}
