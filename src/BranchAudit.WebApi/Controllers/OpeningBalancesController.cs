using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-11-28: Inventory phase 2 — «الرصيد الافتتاحي»: upload the branch daily inventory workbook (sheet «01») for the
/// main warehouse or a branch (before its first closed day) → preview → apply (IOpeningBalanceService).
/// </summary>
[Authorize(Policy = Policies.ManageOpeningBalances)]
public class OpeningBalancesController : Controller
{
    private const long MaxFileBytes = 10 * 1024 * 1024;
    private readonly IOpeningBalanceService _service;

    public OpeningBalancesController(IOpeningBalanceService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> Index(int target, string? column, CancellationToken ct) =>
        View(await _service.BuildAsync(target, column, ct));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxFileBytes + 1024 * 1024)]
    public async Task<IActionResult> Preview(int target, string? column, IFormFile? file, CancellationToken ct)
    {
        var vm = await _service.BuildAsync(target, column, ct);
        if (file is null || file.Length == 0)
            vm.ErrorMessages.Add(UiText.T("اختار ملف Excel (.xlsx)."));
        else if (file.Length > MaxFileBytes)
            vm.ErrorMessages.Add(UiText.T("الملف أكبر من 10 م.ب."));
        else if (!Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            vm.ErrorMessages.Add(UiText.T("الملف لازم يكون .xlsx"));
        else
        {
            await using var stream = file.OpenReadStream();
            await _service.PreviewAsync(vm, stream, Path.GetFileName(file.FileName), ct);
        }
        return View("Index", vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(int target, string? payload, string? replaceReason, CancellationToken ct)
    {
        var result = await _service.ApplyAsync(User, target, payload, replaceReason, ct);
        if (result.Status == 404) return NotFound();
        var vm = await _service.BuildAsync(target, null, ct);
        if (result.Ok)
            vm.Message = result.Message;
        else
            vm.ErrorMessages = result.Errors;
        return View("Index", vm);
    }
}
