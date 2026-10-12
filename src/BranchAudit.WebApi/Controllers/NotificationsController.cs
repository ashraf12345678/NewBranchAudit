using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Header-bell actions (2026-09-26). Both are POSTs with anti-forgery tokens (they change state),
/// and both only ever touch the signed-in user's own notifications — INotificationService scopes
/// every lookup/update by the user id passed in here, so a crafted id belonging to someone else is
/// simply "not found". The bell itself is NotificationBellViewComponent.
/// </summary>
[Authorize]
public class NotificationsController : Controller
{
    private readonly INotificationService _notifications;
    private readonly IApplicationDbContext _context;
    private readonly IAuthorizationService _authorization;

    public NotificationsController(INotificationService notifications, IApplicationDbContext context,
        IAuthorizationService authorization)
    {
        _notifications = notifications;
        _context = context;
        _authorization = authorization;
    }

    /// <summary>Marks the notification read (if it's the caller's) and goes to what it's about.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Open(int id)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return Challenge();

        var notification = await _notifications.MarkReadAsync(userId, id);
        if (notification is null)
            return NotFound();

        // 2026-10-07: a ticket notification for the MaintenanceManager (no ticket pages anymore — including
        // notifications stored before it lost them) opens the ticket's work order instead. Other roles: unchanged.
        if (notification.RelatedEntityType == NotificationEntityType.Ticket
            && (await _authorization.AuthorizeAsync(User, Policies.ViewMaintenance)).Succeeded // 2026-10-09: was the MaintenanceManager role
            && !(await _authorization.AuthorizeAsync(User, Policies.ViewTickets)).Succeeded)
        {
            var workOrderId = await _context.WorkOrders
                .Where(w => w.TicketId == notification.RelatedEntityId)
                .Select(w => (int?)w.Id)
                .FirstOrDefaultAsync();
            if (workOrderId is int woId)
                return Redirect(EntityLinks.For(Url, NotificationEntityType.WorkOrder, woId));

            TempData["ToastError"] = UiText.T("التذكرة دي مالهاش أمر عمل، ومش متاحة لك.");
            var (action, controller) = await LandingPage.ForAsync(User, _authorization);
            return RedirectToAction(action, controller);
        }

        return Redirect(EntityLinks.For(Url, notification.RelatedEntityType, notification.RelatedEntityId));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null)
            return Challenge();

        await _notifications.MarkAllReadAsync(userId);

        var referer = Request.Headers.Referer.ToString();
        return Url.IsLocalUrl(referer) || IsSameHost(referer) ? Redirect(referer) : RedirectToAction("Index", "Home");
    }

    private bool IsSameHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && string.Equals(uri.Host, Request.Host.Host, StringComparison.OrdinalIgnoreCase);
}
