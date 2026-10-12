using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-09 (positions plan, phase 2): what to show as someone's job title — their position's name
/// («المسمى الوظيفي», UiLanguage.Pick), or the old role label (MaintenanceText.RoleLabel) for a user who has
/// no position yet. Replaces role labels in «أنشأها: … · …», the sidebar user card and the work-order reporter.
/// Role names already STORED in logs (WorkOrderStageLog.ActorRole …) keep MaintenanceText.RoleLabel.
/// </summary>
public static class PositionLabels
{
    public static async Task<string?> ForUserAsync(IApplicationDbContext context, UserManager<ApplicationUser> userManager, ApplicationUser user)
    {
        if (user.PositionId is int positionId)
        {
            var position = await context.Positions.AsNoTracking()
                .Where(p => p.Id == positionId)
                .Select(p => new { p.Name, p.NameEn })
                .FirstOrDefaultAsync();
            if (position is not null)
                return UiLanguage.Pick(position.Name, position.NameEn);
        }

        var role = (await userManager.GetRolesAsync(user)).FirstOrDefault();
        return role is null ? null : MaintenanceText.RoleLabel(role);
    }
}
