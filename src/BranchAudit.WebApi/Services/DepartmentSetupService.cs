using BranchAudit.WebApi.Authorization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-07: setup problems with the departments' «دور القسم في النظام» flags, shown as warnings
/// instead of failing silently (a ticket routed to an unflagged department simply gets no work
/// order). Departments/Index shows all of them; MaintenanceHome shows the maintenance ones to
/// QualityManager / OperationsManager / MaintenanceManager.
/// </summary>
public interface IDepartmentSetupService
{
    Task<DepartmentSetupWarnings> GetWarningsAsync();
}

public class DepartmentSetupWarnings
{
    /// <summary>No active maintenance department, it has no manager, or a MaintenanceManager manages an unflagged department.</summary>
    public List<string> Maintenance { get; } = new();

    /// <summary>No active operations / quality department (new employees in those roles get no department).</summary>
    public List<string> Other { get; } = new();
}

public class DepartmentSetupService : IDepartmentSetupService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPermissionService _permissions;

    public DepartmentSetupService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IPermissionService permissions)
    {
        _context = context;
        _userManager = userManager;
        _permissions = permissions;
    }

    public async Task<DepartmentSetupWarnings> GetWarningsAsync()
    {
        var result = new DepartmentSetupWarnings();
        var departments = await _context.Departments.AsNoTracking().ToListAsync();

        var maintenance = departments.FirstOrDefault(d => d.IsMaintenance && d.IsActive);
        if (maintenance is null)
        {
            result.Maintenance.Add(UiText.T("لا يوجد قسم نشط محدد كـ«قسم صيانة» — التذاكر المحولة لأي قسم مش هتعمل أوامر عمل. حدده من شاشة الأقسام («دور القسم في النظام»)."));
        }
        else
        {
            var hasManager = await _userManager.Users.AnyAsync(u => u.IsActive && u.ManagedDepartmentId == maintenance.Id);
            if (!hasManager)
                result.Maintenance.Add(UiText.T("قسم الصيانة «{0}» مالوش مدير نشط — محدش هيستلم أوامر العمل الجديدة.",
                    UiLanguage.Pick(maintenance.Name, maintenance.NameEn)));
        }

        // The original bug: the MaintenanceManager handles a department that isn't flagged, so its
        // tickets reach them but never get a work order.
        var departmentById = departments.ToDictionary(d => d.Id);
        // 2026-10-09 (positions plan, phase 2): maintenance managers = holders of ManageWorkOrders (was the role).
        foreach (var manager in await _permissions.UsersHoldingAsync(Policies.ManageWorkOrders))
        {
            if (!manager.IsActive || manager.ManagedDepartmentId is not int managedId
                || !departmentById.TryGetValue(managedId, out var managed) || managed.IsMaintenance)
                continue;
            result.Maintenance.Add(UiText.T("{0} (مدير صيانة) بيدير قسم «{1}» وهو مش محدد كـ«قسم صيانة» — التذاكر المحولة له مش بتعمل أوامر عمل.",
                manager.FullName, UiLanguage.Pick(managed.Name, managed.NameEn)));

            // 2026-10-07: the MaintenanceManager has no ticket pages anymore, so open tickets on that
            // department are invisible to it until they are re-routed (§5.4) and backfilled.
            var stuck = await _context.Tickets.CountAsync(t => t.AssignedToDepartmentId == managed.Id
                && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected);
            if (stuck > 0)
                result.Maintenance.Add(UiText.T("فيه {0} تذكرة مفتوحة على قسم «{1}» مش ظاهرة لمدير الصيانة (مالوش صفحات تذاكر) — حوّلها لقسم الصيانة وبعدين «إنشاء أوامر العمل الناقصة».",
                    stuck, UiLanguage.Pick(managed.Name, managed.NameEn)));
        }

        // 2026-10-08: «نوع صيانة» (TicketType.IsMaintenance) — without it nothing is routed automatically. And
        // maintenance-type tickets with no department (no «قسم صيانة» when they were created, a manual ticket whose
        // creator chose «بدون», or older tickets) never get a work order until they are routed and backfilled.
        var maintenanceType = await _context.TicketTypes.AsNoTracking().FirstOrDefaultAsync(t => t.IsMaintenance);
        if (maintenanceType is null)
        {
            result.Maintenance.Add(UiText.T("لا يوجد نوع تذكرة محدد كـ«نوع صيانة» — تذاكر الزيارات مش هتتحول لقسم الصيانة تلقائيًا. حدده من شاشة أنواع التذاكر."));
        }
        else
        {
            var unrouted = await _context.Tickets.CountAsync(t => t.TicketTypeId == maintenanceType.Id
                && t.AssignedToDepartmentId == null
                && (t.Status == TicketStatus.Open || t.Status == TicketStatus.InProgress || t.Status == TicketStatus.Reopened));
            if (unrouted > 0)
                result.Maintenance.Add(UiText.T("فيه {0} تذكرة مفتوحة من نوع «{1}» من غير قسم — مش هيتعمل لها أمر عمل. حوّلها لقسم الصيانة وبعدين «إنشاء أوامر العمل الناقصة».",
                    unrouted, UiLanguage.Pick(maintenanceType.Name, maintenanceType.NameEn)));
        }

        // 2026-10-09 (positions plan, phase 2): an employee's department is their position's now, so the old
        // "no department flagged IsOperations / IsQuality" warnings are obsolete (decision 8). Instead: a seeded
        // position that should live in a department but has none (its employees are saved without a department).
        var homeless = await _context.Positions
            .Where(p => p.IsActive && p.LegacyRole != null && p.DepartmentId == null)
            .Select(p => new { p.Name, p.NameEn, p.LegacyRole })
            .ToListAsync();
        foreach (var p in homeless.Where(p => RoleDepartmentMapping.SystemRoleFor(p.LegacyRole!.Value) != DepartmentSystemRole.None))
            result.Other.Add(UiText.T("المسمى «{0}» مش مربوط بقسم — الموظفين عليه هيتحفظوا من غير قسم.", UiLanguage.Pick(p.Name, p.NameEn)));

        return result;
    }
}
