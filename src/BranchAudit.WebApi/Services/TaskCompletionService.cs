using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// 2026-10-12 (Trello board, decision 6): the ONE place a task copy changes status. «تم التنفيذ» (TasksController.Complete),
/// dragging a card into «تمت» and the «نقل» popover all run <see cref="ChangeStatusAsync"/>:
///   → Done: CompletedAt, the «نفذ المهمة» system line (pushed live over SignalR) and a notification to the creator
///     (not when the creator completes it themselves).
///   Done → anything: reopen — CompletedAt cleared, system line «أعاد فتح المهمة», no notification.
///   Pending ↔ InProgress: system line «نقل المهمة من «X» إلى «Y»», no notification.
/// Stored texts stay Arabic. The caller has already checked the user is the copy's assignee.
/// </summary>
public interface ITaskCompletionService
{
    /// <summary>Changes the tracked <paramref name="task"/> to <paramref name="status"/> and saves. False = it already was.</summary>
    Task<bool> ChangeStatusAsync(WorkTask task, WorkTaskStatus status, string userId);

    /// <summary>The Arabic column name stored in system lines.</summary>
    static string StoredStatusName(WorkTaskStatus status) => status switch
    {
        WorkTaskStatus.InProgress => "قيد التنفيذ",
        WorkTaskStatus.Done => "تمت",
        _ => "جديدة"
    };
}

public class TaskCompletionService : ITaskCompletionService
{
    private readonly IApplicationDbContext _context;
    private readonly ITaskConversationService _conversations;
    private readonly INotificationService _notifications;
    private readonly UserManager<ApplicationUser> _userManager;

    public TaskCompletionService(IApplicationDbContext context, ITaskConversationService conversations,
        INotificationService notifications, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _conversations = conversations;
        _notifications = notifications;
        _userManager = userManager;
    }

    public async Task<bool> ChangeStatusAsync(WorkTask task, WorkTaskStatus status, string userId)
    {
        var from = task.Status;
        if (from == status)
            return false;

        task.Status = status;
        task.UpdatedAt = DateTime.UtcNow;
        task.UpdatedBy = userId;
        string body;
        if (status == WorkTaskStatus.Done)
        {
            task.CompletedAt = task.UpdatedAt;
            body = "نفذ المهمة";
        }
        else if (from == WorkTaskStatus.Done)
        {
            task.CompletedAt = null;
            body = "أعاد فتح المهمة";
        }
        else
        {
            body = $"نقل المهمة من «{ITaskCompletionService.StoredStatusName(from)}» إلى «{ITaskCompletionService.StoredStatusName(status)}»";
        }

        // A system line in the shared conversation, so everyone in it sees the change — pushed live to anyone
        // viewing it (system lines never notify).
        task.BatchId ??= Guid.NewGuid();
        var systemLine = new TaskComment
        {
            BatchId = task.BatchId.Value,
            AuthorUserId = userId,
            CreatedBy = userId,
            Body = body,
            IsSystem = true
        };
        _context.TaskComments.Add(systemLine);
        await _context.SaveChangesAsync(CancellationToken.None);
        await _conversations.BroadcastAsync(systemLine);

        if (status == WorkTaskStatus.Done && task.CreatedByUserId != userId)
        {
            var completer = await _userManager.FindByIdAsync(userId);
            await _notifications.NotifyAsync(task.CreatedByUserId,
                $"{completer?.FullName ?? "مستخدم"} نفذ المهمة: {task.Title}",
                NotificationEntityType.Task, task.Id);
        }
        return true;
    }
}
