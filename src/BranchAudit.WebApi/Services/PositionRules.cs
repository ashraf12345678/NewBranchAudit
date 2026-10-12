using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-09 (positions plan, phase 3): the rules for a position's shape — shared by PositionsController
/// (create / edit / «يتبع» on the hierarchy screen). Every message is Arabic through UiText.
///   • name required; department (if any) active;
///   • «مدير القسم» only with a department, one ACTIVE manager position per department (also a filtered unique index);
///   • «يتبع» (ReportsTo): an active position, never itself or one of its own descendants (the tree has no cycles);
///   • a department's manager position is above that department's other positions: a non-manager position of a
///     department that has a manager position must report to that manager or to someone under it.
/// </summary>
public static class PositionRules
{
    public static async Task<List<string>> ValidateAsync(IApplicationDbContext context, int? positionId, string? name,
        int? departmentId, bool isManager, int? reportsToPositionId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
            errors.Add(UiText.T("اسم المسمى مطلوب."));

        if (departmentId is int d && !await context.Departments.AnyAsync(x => x.Id == d && x.IsActive))
            errors.Add(UiText.T("القسم المحدد غير صالح أو غير نشط."));

        if (isManager)
        {
            if (departmentId is null)
                errors.Add(UiText.T("مسمى «مدير القسم» لازم يكون جوه قسم."));
            else if (await context.Positions.AnyAsync(p => p.DepartmentId == departmentId && p.IsDepartmentManager && p.IsActive && p.Id != positionId))
                errors.Add(UiText.T("القسم ده له مسمى «مدير القسم» بالفعل — مسمى واحد بس."));
        }

        if (reportsToPositionId is int parentId)
        {
            var all = await context.Positions.Select(p => new { p.Id, p.ReportsToPositionId, p.IsActive }).ToListAsync();
            var parent = all.FirstOrDefault(p => p.Id == parentId);
            if (parent is null || !parent.IsActive)
                errors.Add(UiText.T("المسمى اللي «يتبعه» غير صالح أو غير نشط."));
            else if (positionId is int self && (parentId == self || IsDescendant(all.ToDictionary(p => p.Id, p => p.ReportsToPositionId), parentId, self)))
                errors.Add(UiText.T("مينفعش المسمى يتبع نفسه أو حد تحته في الهيكل."));
            else if (!isManager && departmentId is int dept)
            {
                var manager = await context.Positions
                    .Where(p => p.DepartmentId == dept && p.IsDepartmentManager && p.IsActive && p.Id != positionId)
                    .Select(p => new { p.Id, p.Name, p.NameEn })
                    .FirstOrDefaultAsync();
                if (manager is not null && parentId != manager.Id
                    && !IsDescendant(all.ToDictionary(p => p.Id, p => p.ReportsToPositionId), parentId, manager.Id))
                    errors.Add(UiText.T("مسميات القسم لازم تكون تحت «{0}» (مدير القسم) في الهيكل.", UiLanguage.Pick(manager.Name, manager.NameEn)));
            }
        }

        return errors;
    }

    /// <summary>True when <paramref name="candidateId"/> sits somewhere under <paramref name="ancestorId"/> (walks the
    /// candidate's parents; stops on a loop already in the data).</summary>
    public static bool IsDescendant(IReadOnlyDictionary<int, int?> parentOf, int candidateId, int ancestorId)
    {
        var seen = new HashSet<int>();
        var current = parentOf.GetValueOrDefault(candidateId);
        while (current is int c && seen.Add(c))
        {
            if (c == ancestorId)
                return true;
            current = parentOf.GetValueOrDefault(c);
        }
        return false;
    }

    /// <summary>Why a position can't be soft-deleted, or null: held by an active user, has active positions under it,
    /// or is «مسؤول النظام».</summary>
    public static async Task<string?> DeleteRefusalAsync(IApplicationDbContext context, IQueryable<Infrastructure.Identity.ApplicationUser> users, Position position)
    {
        if (position.LegacyRole == UserRole.SystemAdmin)
            return UiText.T("مسمى «مسؤول النظام» مش بيتحذف.");
        var holders = await users.CountAsync(u => u.IsActive && u.PositionId == position.Id);
        if (holders > 0)
            return UiText.T("المسمى ده عليه {0} موظف نشط — انقلهم لمسمى تاني الأول.", holders);
        if (await context.Positions.AnyAsync(p => p.IsActive && p.ReportsToPositionId == position.Id))
            return UiText.T("فيه مسميات نشطة بتتبع المسمى ده — غيّر «يتبع» بتاعها الأول.");
        return null;
    }
}
