using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: «منيو الفرع» (mockup 5) — availability + price per size for one branch; «إعادة الضبط لمنيو الشركة»;
/// «أسعار مختلفة عن الرئيس». Every rule lives in IBranchMenuService (ManageBranchMenu + branch scope).
/// Not built (brief): «حالة المكونات» / «اطلب المكونات الناقصة» — branch balances are not reliable until phases 2 and 4.
/// </summary>
[Authorize(Policy = Policies.ManageBranchMenu)]
public class BranchMenuController : Controller
{
    private readonly IBranchMenuService _service;

    public BranchMenuController(IBranchMenuService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> Index(int? branchId, string? filter, CancellationToken ct)
    {
        var branches = await _service.BranchesAsync(User, ct);
        if (branches.Count == 0)
            return Forbid();
        var vm = await _service.BuildAsync(User, branchId ?? branches[0].Id, filter, ct);
        return vm is null ? Forbid() : View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(BranchMenuInput input, CancellationToken ct)
    {
        var result = await _service.SaveAsync(User, input, ct);
        switch (result.Status)
        {
            case 403:
                return Forbid();
            case 200:
                TempData["ToastSuccess"] = result.Message;
                return RedirectToAction(nameof(Index), new { branchId = input.BranchId });
            case 409:
                TempData["ToastError"] = result.Message;
                return RedirectToAction(nameof(Index), new { branchId = input.BranchId });
            default: // 202 confirm / 400 errors — the page again with what was typed
                Response.StatusCode = result.Status == 202 ? 200 : 400;
                return View(nameof(Index), result.Again);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset(int branchId, CancellationToken ct)
    {
        var result = await _service.ResetAsync(User, branchId, ct);
        if (result.Status == 403)
            return Forbid();
        TempData["ToastSuccess"] = result.Message;
        return RedirectToAction(nameof(Index), new { branchId });
    }

    [HttpGet]
    public async Task<IActionResult> Deviations(CancellationToken ct) => View(await _service.DeviationsAsync(User, ct));
}
