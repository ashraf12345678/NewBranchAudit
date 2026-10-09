using System.Globalization;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Visits.Commands.CancelVisit;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Visits.Commands.VisitGroups;

/// <summary>
/// 2026-10-09: «حذف» a «زيارة مجمّعة» occurrence = soft cancel of the group AND all its parts (same reason
/// as CancelVisitCommandHandler: a cancelled row keeps its date, so the recurrence top-up never recreates
/// it). "This and all following" cancels every later cancellable occurrence of the series and stops it
/// (RecurrenceEndDate on every occurrence). An occurrence with a submitted part is never cancelled — the
/// existing "a completed visit is never cancelled" rule.
/// </summary>
public class CancelVisitGroupCommand : IRequest<int>
{
    public int VisitGroupId { get; set; }
    public CancelVisitScope Scope { get; set; } = CancelVisitScope.ThisOnly;
}

public class CancelVisitGroupCommandHandler : IRequestHandler<CancelVisitGroupCommand, int>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationService _notifications;

    public CancelVisitGroupCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, INotificationService notifications)
    {
        _context = context;
        _currentUser = currentUser;
        _notifications = notifications;
    }

    public async Task<int> Handle(CancelVisitGroupCommand request, CancellationToken cancellationToken)
    {
        var group = await _context.VisitGroups
            .Include(g => g.Branch)
            .Include(g => g.Parts)
            .FirstOrDefaultAsync(g => g.Id == request.VisitGroupId, cancellationToken)
            ?? throw new ValidationAppException("VisitGroupId", "الزيارة المحددة غير موجودة.");

        if (group.IsCancelled)
            throw new ValidationAppException("VisitGroupId", "تم إلغاء هذه الزيارة بالفعل.");
        if (group.IsClosed || group.Parts.Any(p => p.IsCompleted || p.AuditId.HasValue))
            throw new ValidationAppException("VisitGroupId", "لا يمكن حذف زيارة مجمّعة تم تنفيذ جزء منها.");

        var toCancel = new List<VisitGroup> { group };
        var series = request.Scope == CancelVisitScope.ThisAndFollowing && group.RecurrenceGroupId.HasValue;
        if (series)
        {
            var seriesId = group.RecurrenceGroupId!.Value;
            toCancel = await _context.VisitGroups.Cancellable()
                .Include(g => g.Parts)
                .Where(g => g.RecurrenceGroupId == seriesId && g.ScheduledDate >= group.ScheduledDate)
                .ToListAsync(cancellationToken);

            // وقف السلسلة: آخر يوم مسموح فيه بمناسبات = اليوم اللي قبل الزيارة دي (لو متوقفة قبل كده عند
            // تاريخ أبكر، نسيبه) — نفس CancelVisitCommandHandler.
            var endDate = group.ScheduledDate.AddDays(-1);
            foreach (var row in await _context.VisitGroups.Where(g => g.RecurrenceGroupId == seriesId).ToListAsync(cancellationToken))
                if (row.RecurrenceEndDate is null || row.RecurrenceEndDate > endDate)
                    row.RecurrenceEndDate = endDate;
        }

        var now = DateTime.UtcNow;
        var userId = _currentUser.UserId;
        foreach (var g in toCancel)
        {
            g.CancelledAt = now;
            g.CancelledByUserId = userId;
            foreach (var part in g.Parts.Where(p => p.CancelledAt == null))
            {
                part.CancelledAt = now;
                part.CancelledByUserId = userId;
            }
        }
        await _context.SaveChangesAsync(cancellationToken);

        // One notification per supervisor of this occurrence (stored in Arabic, like the others).
        var date = group.ScheduledDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var message = series && toCancel.Count > 1
            ? $"تم إلغاء الزيارة المجمّعة لفرع {group.Branch.Name} بتاريخ {date} وكل الزيارات المتكررة بعدها ({toCancel.Count} زيارات)"
            : $"تم إلغاء الزيارة المجمّعة لفرع {group.Branch.Name} بتاريخ {date}";
        foreach (var part in group.Parts.GroupBy(p => p.SupervisorId).Select(g => g.First()))
            await _notifications.NotifyAsync(part.SupervisorId, message, NotificationEntityType.Visit, part.Id, cancellationToken);

        return toCancel.Count;
    }
}
