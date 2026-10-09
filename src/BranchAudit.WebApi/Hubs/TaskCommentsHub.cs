using System.Security.Claims;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BranchAudit.WebApi.Hubs;

/// <summary>
/// Real-time task comments (2026-09-27). A task page calls JoinTask(taskId) after connecting; the
/// connection joins that task's conversation group only if the signed-in user may open the task
/// (creator or recipient — same rule as TasksController.Details). New comments are NOT sent through
/// the hub: they are still POSTed to TasksController.Comment (same validation + notifications),
/// which then broadcasts them to the group via ITaskConversationService.BroadcastAsync.
/// Uses the normal auth cookie; SignalR falls back from WebSockets to SSE / long polling on hosts
/// where WebSockets aren't enabled.
/// </summary>
[Authorize]
public class TaskCommentsHub : Hub
{
    private readonly ITaskConversationService _conversations;

    public TaskCommentsHub(ITaskConversationService conversations)
    {
        _conversations = conversations;
    }

    /// <summary>Returns false (and joins nothing) when the caller isn't in the task's conversation.</summary>
    public async Task<bool> JoinTask(int taskId)
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return false;

        var batchId = await _conversations.GetConversationForUserAsync(taskId, userId);
        if (batchId is null)
            return false;

        await Groups.AddToGroupAsync(Context.ConnectionId, ITaskConversationService.GroupName(batchId.Value));
        return true;
    }
}
