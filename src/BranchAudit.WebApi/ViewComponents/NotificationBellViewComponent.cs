using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.ViewComponents;

/// <summary>
/// The header bell (2026-09-26): unread count + the 10 newest notifications of the signed-in
/// user, read from the database on every page load (no polling / SignalR — a refresh shows new
/// ones). Rendered by _Layout.cshtml for authenticated users only.
/// </summary>
public class NotificationBellViewComponent : ViewComponent
{
    private const int RecentCount = 10;

    private readonly INotificationService _notifications;

    public NotificationBellViewComponent(INotificationService notifications)
    {
        _notifications = notifications;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        var userId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return Content(string.Empty);

        var recent = await _notifications.GetRecentAsync(userId, RecentCount);
        var vm = new NotificationBellViewModel
        {
            UnreadCount = await _notifications.GetUnreadCountAsync(userId),
            Items = recent.Select(n => new NotificationItemViewModel
            {
                Id = n.Id,
                Message = n.Message,
                IsRead = n.IsRead,
                TimeAgo = TimeAgoText.From(n.CreatedAt),
                Icon = n.RelatedEntityType switch
                {
                    NotificationEntityType.Ticket => "alert-triangle",
                    NotificationEntityType.Task => "clipboard-check",
                    NotificationEntityType.AssessmentAssignment => "graduation-cap",
                    NotificationEntityType.WorkOrder => "wrench",
                    NotificationEntityType.MaintenanceReport => "chart-column",
                    NotificationEntityType.VisitGroup => "layers",
                    NotificationEntityType.VisitInfo => "calendar-x",
                    NotificationEntityType.StockRequest => "package",
                    NotificationEntityType.StockTransfer => "arrow-left-right",
                    _ => "calendar-clock"
                }
            }).ToList()
        };
        return View(vm);
    }
}
