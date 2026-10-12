using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Entities;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Hubs;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>A participant of a task conversation: their own copy (creator → first copy), and branch for a branch copy.</summary>
public sealed record TaskParticipant(int TaskId, bool IsCreator, string? BranchName);

/// <summary>
/// A task's shared conversation (2026-09-27) — one thread per task submission (WorkTask.BatchId),
/// shared by the creator and every recipient. Used by TasksController (read/write, notifications)
/// and TaskCommentsHub (real-time), so "who is in the conversation" and "what a comment looks like"
/// are defined once.
/// </summary>
public interface ITaskConversationService
{
    /// <summary>The conversation key of a task the user may open (creator or recipient of that copy),
    /// or null when they may not. Assigns a BatchId on the spot if the task has none.</summary>
    Task<Guid?> GetConversationForUserAsync(int taskId, string userId);

    Task<Dictionary<string, TaskParticipant>> GetParticipantsAsync(Guid batchId);

    /// <summary>The whole thread, oldest first, rendered for <paramref name="viewerId"/>.</summary>
    Task<List<TaskCommentViewModel>> GetThreadAsync(Guid batchId, string viewerId);

    /// <summary>Pushes a just-saved comment to everyone currently viewing the conversation.</summary>
    Task BroadcastAsync(TaskComment comment);

    /// <summary>SignalR group name of a conversation.</summary>
    static string GroupName(Guid batchId) => $"task-batch-{batchId:N}";
}

public class TaskConversationService : ITaskConversationService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IHubContext<TaskCommentsHub> _hub;

    public TaskConversationService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IHubContext<TaskCommentsHub> hub)
    {
        _context = context;
        _userManager = userManager;
        _hub = hub;
    }

    public async Task<Guid?> GetConversationForUserAsync(int taskId, string userId)
    {
        var task = await _context.WorkTasks.AsNoTracking()
            .Where(t => t.Id == taskId && (t.AssignedToUserId == userId || t.CreatedByUserId == userId))
            .Select(t => new { t.Id, t.BatchId })
            .FirstOrDefaultAsync();
        if (task is null)
            return null;
        if (task.BatchId.HasValue)
            return task.BatchId.Value;

        // Safety net: every task gets a BatchId at creation and the AddTaskComments migration
        // backfills older ones, but a database migrated before that backfill existed can still
        // have a NULL — assign one without overwriting a value another request just set.
        var newId = Guid.NewGuid();
        await _context.WorkTasks
            .Where(t => t.Id == taskId && t.BatchId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.BatchId, (Guid?)newId));
        return await _context.WorkTasks.Where(t => t.Id == taskId).Select(t => t.BatchId).FirstAsync();
    }

    public async Task<Dictionary<string, TaskParticipant>> GetParticipantsAsync(Guid batchId)
    {
        var copies = await _context.WorkTasks.AsNoTracking()
            .Where(t => t.BatchId == batchId)
            .OrderBy(t => t.Id)
            .Select(t => new { t.Id, t.AssignedToUserId, t.CreatedByUserId, t.IsArchived, BranchName = t.Branch != null ? (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name) : null })
            .ToListAsync();
        // 2026-10-12: people taken off a task (their copy archived) leave the conversation — unless the whole task is archived.
        if (copies.Any(c => !c.IsArchived))
            copies = copies.Where(c => !c.IsArchived).ToList();

        var result = new Dictionary<string, TaskParticipant>();
        foreach (var c in copies)
            result.TryAdd(c.AssignedToUserId, new TaskParticipant(c.Id, false, c.BranchName));
        if (copies.Count > 0)
        {
            var creatorId = copies[0].CreatedByUserId;
            result[creatorId] = result.TryGetValue(creatorId, out var own)
                ? own with { IsCreator = true }          // creator who is also a recipient keeps their copy
                : new TaskParticipant(copies[0].Id, true, null);
        }
        return result;
    }

    public async Task<List<TaskCommentViewModel>> GetThreadAsync(Guid batchId, string viewerId)
    {
        var comments = await _context.TaskComments.AsNoTracking()
            .Where(c => c.BatchId == batchId)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .ToListAsync();
        var participants = await GetParticipantsAsync(batchId);
        var names = await NamesAsync(comments.Select(c => c.AuthorUserId));
        // 2026-10-12: images/files sent with a comment (TaskAttachment.CommentId).
        var files = (await _context.TaskAttachments.AsNoTracking()
                .Where(a => a.BatchId == batchId && a.IsActive && a.CommentId != null)
                .OrderBy(a => a.Id)
                .ToListAsync())
            .ToLookup(a => a.CommentId!.Value);
        return comments.Select(c =>
        {
            var vm = ToViewModel(c, viewerId, participants, names);
            vm.Attachments = files[c.Id].Select(a => TaskBoardService.ToAttachmentViewModel(a, false)).ToList();
            return vm;
        }).ToList();
    }

    public async Task BroadcastAsync(TaskComment comment)
    {
        var participants = await GetParticipantsAsync(comment.BatchId);
        var names = await NamesAsync(new[] { comment.AuthorUserId });
        // "IsMine" differs per viewer, so the client decides it from AuthorUserId.
        var vm = ToViewModel(comment, viewerId: string.Empty, participants, names);
        var files = await _context.TaskAttachments.AsNoTracking()
            .Where(a => a.CommentId == comment.Id && a.IsActive)
            .OrderBy(a => a.Id)
            .ToListAsync();
        await _hub.Clients.Group(ITaskConversationService.GroupName(comment.BatchId)).SendAsync("commentAdded", new
        {
            id = comment.Id,
            authorUserId = comment.AuthorUserId,
            authorName = vm.AuthorName,
            authorTag = vm.AuthorTag,
            body = vm.Body,
            isSystem = vm.IsSystem,
            timeAgo = vm.TimeAgo,
            createdAtText = vm.CreatedAtText,
            // 2026-10-12: the client builds the URLs (Tasks/AttachmentDownload/{id}) — same markup as _TaskComments.
            attachments = files.Select(a => TaskBoardService.ToAttachmentViewModel(a, false))
                .Select(a => new { id = a.Id, fileName = a.FileName, isImage = a.IsImage, kind = a.Kind, sizeText = a.SizeText })
        });
    }

    private async Task<Dictionary<string, string>> NamesAsync(IEnumerable<string> userIds)
    {
        var ids = userIds.Distinct().ToList();
        return await _userManager.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    private static TaskCommentViewModel ToViewModel(TaskComment c, string viewerId,
        Dictionary<string, TaskParticipant> participants, Dictionary<string, string> names)
    {
        participants.TryGetValue(c.AuthorUserId, out var p);
        return new TaskCommentViewModel
        {
            Id = c.Id,
            AuthorUserId = c.AuthorUserId,
            AuthorName = names.GetValueOrDefault(c.AuthorUserId, UiText.T("غير معروف")),
            AuthorTag = p?.IsCreator == true ? UiText.T("منشئ المهمة") : p?.BranchName is { } b ? UiText.T("فرع {0}", b) : null,
            Body = c.Body,
            IsMine = c.AuthorUserId == viewerId,
            IsSystem = c.IsSystem,
            TimeAgo = TimeAgoText.From(c.CreatedAt),
            CreatedAtText = c.CreatedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " UTC"
        };
    }
}
