using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-07: a home page's «مهامي» card — WorkTasks assigned to the user that are still Pending (the Tasks
/// feature has only Pending/Done). Moved out of MaintenanceHomeController (unchanged rules) so the Operations
/// Manager home shows the same list. Overdue first, then the nearest due date, then undated; newest first within
/// each. «جديدة» = assigned in the last 24 hours (tasks have no read/seen flag). Counts cover every open task.
/// </summary>
public static class MyTasksQuery
{
    public static async Task<MyTasksSummary> BuildAsync(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        string userId, int take, CancellationToken ct = default)
    {
        var today = AppClock.Today;
        var newSince = DateTime.UtcNow.AddHours(-24);
        var open = await context.WorkTasks.AsNoTracking()
            .Where(t => t.AssignedToUserId == userId && t.Status != WorkTaskStatus.Done && !t.IsArchived) // 2026-10-12: open = Pending or InProgress, not archived
            .Select(t => new { t.Id, t.Title, t.CreatedByUserId, t.DueDate, t.CreatedAt })
            .ToListAsync(ct);

        var top = open
            .OrderBy(t => t.DueDate < today ? 0 : t.DueDate.HasValue ? 1 : 2)
            .ThenBy(t => t.DueDate)
            .ThenByDescending(t => t.CreatedAt)
            .Take(take)
            .ToList();
        var creatorIds = top.Select(t => t.CreatedByUserId).Distinct().ToList();
        var names = await userManager.Users.Where(u => creatorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return new MyTasksSummary
        {
            Open = open.Count,
            Overdue = open.Count(t => t.DueDate < today),
            New = open.Count(t => t.CreatedAt >= newSince),
            Rows = top.Select(t => new HomeTaskRow
            {
                Id = t.Id,
                Title = t.Title,
                AssignedByName = names.GetValueOrDefault(t.CreatedByUserId),
                DueDate = t.DueDate,
                CreatedAt = t.CreatedAt,
                IsOverdue = t.DueDate < today,
                IsDueToday = t.DueDate == today,
                IsNew = t.CreatedAt >= newSince
            }).ToList()
        };
    }
}

public class MyTasksSummary
{
    public int Open { get; set; }
    public int Overdue { get; set; }
    public int New { get; set; }
    public List<HomeTaskRow> Rows { get; set; } = new();
}
