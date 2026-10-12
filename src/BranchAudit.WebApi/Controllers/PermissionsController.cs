using System.Text.Json;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// «مصفوفة الصلاحيات» — 2026-10-09 (positions plan, phase 3, design 02). Rows = the fixed catalog
/// (Domain/Permissions/PermissionCatalog) grouped by area; columns = active positions. Each cell cycles
/// — → خاص → قسمه → فروعه → الكل on the page; «حفظ التغييرات» posts every changed cell in ONE request,
/// validated here (active position, catalog key, defined scope) and applied as PositionPermission rows; the
/// permission cache is dropped. SystemAdmin only (ManagePositions — fixed, decision 6). The organization
/// administration (departments, positions, matrix, hierarchy, employees, branches, ticket types) is not in the
/// catalog, so it can never appear here.
/// </summary>
[Authorize(Policy = Policies.ManagePositions)]
public class PermissionsController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly IPermissionService _permissions;

    public PermissionsController(IApplicationDbContext context, IPermissionService permissions)
    {
        _context = context;
        _permissions = permissions;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? positionId)
    {
        var positions = await _context.Positions.Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.NameEn, DepartmentName = p.Department == null ? null : p.Department.Name, DepartmentNameEn = p.Department == null ? null : p.Department.NameEn })
            .ToListAsync();
        var ids = positions.Select(p => p.Id).ToList();
        var grants = await _context.PositionPermissions.Where(g => ids.Contains(g.PositionId)).ToListAsync();

        var vm = new PermissionMatrixViewModel
        {
            FocusPositionId = positionId,
            Columns = positions.Select(p => new MatrixColumn
            {
                PositionId = p.Id,
                Name = UiLanguage.Pick(p.Name, p.NameEn),
                DepartmentName = p.DepartmentName is null ? UiText.T("على مستوى الشركة") : UiLanguage.Pick(p.DepartmentName, p.DepartmentNameEn)
            }).ToList(),
            Groups = PermissionCatalog.All
                .GroupBy(d => d.Group)
                .OrderBy(g => g.Key)
                .Select(g => new MatrixGroup
                {
                    Group = g.Key,
                    Label = UiText.T(PermissionCatalog.GroupLabelAr(g.Key)),
                    Rows = g.Select(d => new MatrixRow
                    {
                        Key = d.Key,
                        Label = UiLanguage.IsEnglish ? d.LabelEn : d.LabelAr,
                        Kind = d.Kind,
                        Hint = UiText.T(d.HintAr)
                    }).ToList()
                })
                .ToList()
        };
        foreach (var g in grants.Where(g => PermissionCatalog.IsKey(g.PermissionKey)))
            vm.Cells[(g.PositionId, g.PermissionKey)] = g.Scope;
        return View(vm);
    }

    public sealed record CellChange(int P, string K, string? S);

    /// <summary>One POST with every changed cell: <paramref name="changes"/> = JSON [{p: positionId, k: key, s: "Own"|"Department"|"Branches"|"All"|null}].</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(string? changes)
    {
        List<CellChange>? list;
        try
        {
            list = JsonSerializer.Deserialize<List<CellChange>>(changes ?? "[]", new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            list = null;
        }
        if (list is null)
        {
            TempData["ToastError"] = UiText.T("التغييرات المرسلة غير صالحة.");
            return RedirectToAction(nameof(Index));
        }
        if (list.Count == 0)
            return RedirectToAction(nameof(Index));

        var activeIds = (await _context.Positions.Where(p => p.IsActive).Select(p => p.Id).ToListAsync()).ToHashSet();
        foreach (var c in list)
        {
            var scopeOk = c.S is null || (Enum.TryParse<PermissionScope>(c.S, out var parsed) && Enum.IsDefined(parsed)
                // 2026-10-12: a Flag key is on (All) or off (null) — any other scope is rejected.
                && (PermissionCatalog.Find(c.K)?.IsFlag != true || parsed == PermissionScope.All));
            if (!activeIds.Contains(c.P) || !PermissionCatalog.IsKey(c.K) || !scopeOk)
            {
                TempData["ToastError"] = UiText.T("التغييرات المرسلة غير صالحة.");
                return RedirectToAction(nameof(Index));
            }
        }

        var positionIds = list.Select(c => c.P).Distinct().ToList();
        var existing = await _context.PositionPermissions.Where(g => positionIds.Contains(g.PositionId)).ToListAsync();
        foreach (var c in list.GroupBy(c => (c.P, c.K)).Select(g => g.Last()))
        {
            var row = existing.FirstOrDefault(g => g.PositionId == c.P && g.PermissionKey == c.K);
            if (c.S is null)
            {
                if (row is not null)
                    _context.PositionPermissions.Remove(row);
            }
            else
            {
                var scope = Enum.Parse<PermissionScope>(c.S);
                if (row is null)
                    _context.PositionPermissions.Add(new PositionPermission { PositionId = c.P, PermissionKey = c.K, Scope = scope });
                else
                    row.Scope = scope;
            }
        }
        await _context.SaveChangesAsync(CancellationToken.None);
        _permissions.InvalidateAll();

        TempData["ToastSuccess"] = UiText.T("تم حفظ {0} تغيير في الصلاحيات.", list.Count);
        return RedirectToAction(nameof(Index));
    }
}
