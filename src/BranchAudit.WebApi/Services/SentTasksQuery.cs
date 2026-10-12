using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// "المهام المرسلة" rows — every task the given user created, one row per submission (grouped by
/// BatchId; older tasks without one stand alone), newest first. Moved out of TasksController.Sent
/// on 2026-09-29 so the QualityManager dashboard's "المهام المرسلة" card shows exactly the same
/// rows (same grouping, same overdue rule) instead of a second copy of the logic.
/// </summary>
public static class SentTasksQuery
{
    public static async Task<List<SentTaskRow>> BuildAsync(
        IApplicationDbContext context, UserManager<ApplicationUser> userManager, string creatorUserId,
        CancellationToken cancellationToken = default)
    {
        var tasks = await context.WorkTasks.AsNoTracking()
            .Include(t => t.Branch)
            // 2026-10-12: personal tasks (sent to yourself) and archived copies are not "sent" tasks.
            .Where(t => t.CreatedByUserId == creatorUserId && t.AssignedToUserId != creatorUserId && !t.IsArchived)
            .ToListAsync(cancellationToken);

        var assigneeIds = tasks.Select(t => t.AssignedToUserId).Distinct().ToList();
        var names = await userManager.Users
            .Where(u => assigneeIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        var batchIds = tasks.Where(t => t.BatchId.HasValue).Select(t => t.BatchId!.Value).Distinct().ToList();
        var commentCounts = await context.TaskComments
            .Where(c => batchIds.Contains(c.BatchId) && !c.IsSystem)
            .GroupBy(c => c.BatchId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var today = AppClock.Today;
        return tasks
            .GroupBy(t => t.BatchId?.ToString() ?? $"task-{t.Id}")
            .Select(g =>
            {
                var first = g.OrderBy(t => t.Id).First();
                var total = g.Count();
                var done = g.Count(t => t.Status == WorkTaskStatus.Done);
                return new SentTaskRow
                {
                    FirstTaskId = first.Id,
                    Title = first.Title,
                    TargetLabel = TargetLabel(first.Target),
                    RecipientSummary = total == 1
                        ? names.GetValueOrDefault(first.AssignedToUserId, UiText.T("غير معروف")) + (first.Branch is not null ? " — " + UiText.T("فرع {0}", UiLanguage.Pick(first.Branch.Name, first.Branch.NameEn)) : string.Empty)
                        : UiText.T("{0} مستلم", total),
                    DueDate = first.DueDate,
                    CreatedAt = first.CreatedAt,
                    Total = total,
                    Done = done,
                    IsOverdue = done < total && first.DueDate.HasValue && first.DueDate.Value < today,
                    CommentCount = first.BatchId.HasValue ? commentCounts.GetValueOrDefault(first.BatchId.Value) : 0
                };
            })
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.FirstTaskId)
            .ToList();
    }

    public static string TargetLabel(WorkTaskTarget target) => target switch
    {
        WorkTaskTarget.Team => UiText.T("الفريق كله"),
        WorkTaskTarget.AllBranches => UiText.T("كل الفروع"),
        WorkTaskTarget.Branch => UiText.T("فرع معين"),
        _ => UiText.T("شخص بعينه")
    };
}
