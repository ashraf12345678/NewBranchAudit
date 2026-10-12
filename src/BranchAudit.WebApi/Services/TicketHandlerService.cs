using BranchAudit.WebApi.Authorization;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Who is a ticket's Handler (2026-09-26). The Handler is not stored anywhere
/// (Ticket.AssignedToUserId is never set); it is derived — the same rule
/// TicketsController.CanResolveTicket enforces for the signed-in user:
///   - ticket routed to a department (AssignedToDepartmentId) → that department's manager
///     (ApplicationUser.ManagedDepartmentId);
///   - otherwise → 2026-10-10 (phase 5): every ResolveTickets holder whose «فروعه» contains the branch (was the
///     BranchManager of the branch, ApplicationUser.ManagedBranchId,
///     which was exactly a BranchManager's branch access in BranchAccessService).
/// This class states that rule from the other two directions the notification and "مهامي"
/// features need ("who handles this ticket" / "which tickets does this user handle"). If the
/// rule in CanResolveTicket ever changes, change it here too.
/// </summary>
public interface ITicketHandlerService
{
    /// <summary>Active users who are the Handler of this ticket right now.</summary>
    Task<List<string>> GetHandlerUserIdsAsync(Ticket ticket, CancellationToken cancellationToken = default);

    /// <summary>Filters <paramref name="tickets"/> to the ones <paramref name="user"/> is the Handler of.</summary>
    Task<IQueryable<Ticket>> WhereHandledByAsync(IQueryable<Ticket> tickets, ApplicationUser user);
}

public class TicketHandlerService : ITicketHandlerService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPermissionService _permissions;
    private readonly IHierarchyResolver _hierarchy;

    public TicketHandlerService(UserManager<ApplicationUser> userManager, IPermissionService permissions, IHierarchyResolver hierarchy)
    {
        _userManager = userManager;
        _permissions = permissions;
        _hierarchy = hierarchy;
    }

    public async Task<List<string>> GetHandlerUserIdsAsync(Ticket ticket, CancellationToken cancellationToken = default)
    {
        if (ticket.AssignedToDepartmentId.HasValue)
        {
            var departmentId = ticket.AssignedToDepartmentId.Value;
            return await _userManager.Users
                .Where(u => u.IsActive && u.ManagedDepartmentId == departmentId)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);
        }

        // 2026-10-10 (positions plan, phase 5): EVERY ResolveTickets holder whose «فروعه» contains the branch (was
        // ViewBranchHome + ManagedBranchId only). Several → the first one to resolve wins (TicketsController.Resolve).
        return (await _hierarchy.BranchActorsAsync(ticket.BranchId, Policies.ResolveTickets)).Select(u => u.Id).ToList();
    }

    public async Task<IQueryable<Ticket>> WhereHandledByAsync(IQueryable<Ticket> tickets, ApplicationUser user)
    {
        var managedDepartmentId = user.ManagedDepartmentId;
        // 2026-10-10 (phase 5): the «فروعه» branches the user resolves tickets for (was ManagedBranchId only).
        var branchIds = await _hierarchy.ActorBranchIdsAsync(user, Policies.ResolveTickets);

        return tickets.Where(t =>
            (t.AssignedToDepartmentId != null && t.AssignedToDepartmentId == managedDepartmentId)
            || (t.AssignedToDepartmentId == null && branchIds.Contains(t.BranchId)));
    }
}
