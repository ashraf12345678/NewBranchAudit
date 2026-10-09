using System.Globalization;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Visits.Commands.CancelVisit;

/// <summary>
/// 2026-10-01: the single place for the visit-cancel rules (the controller only checks the
/// ManageVisits policy + antiforgery and forwards).
///
/// Why a soft cancel and not a delete: recurring occurrences are regenerated from a group's max
/// ScheduledDate (VisitRecurrenceService + SubmitAuditCommandHandler). A deleted row could come
/// back as a "new" occurrence; a cancelled row keeps occupying its date, so it can't. "This and
/// all following" also stops the series (Visit.RecurrenceEndDate on every row of the group), so
/// the top-up never extends it again. Earlier occurrences are never touched.
/// </summary>
public class CancelVisitCommandHandler : IRequestHandler<CancelVisitCommand, CancelVisitResult>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationService _notifications;

    public CancelVisitCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, INotificationService notifications)
    {
        _context = context;
        _currentUser = currentUser;
        _notifications = notifications;
    }

    public async Task<CancelVisitResult> Handle(CancelVisitCommand request, CancellationToken cancellationToken)
    {
        var visit = await _context.Visits
            .Include(v => v.Branch)
            .FirstOrDefaultAsync(v => v.Id == request.VisitId, cancellationToken);

        if (visit is null)
            throw new ValidationAppException("VisitId", "الزيارة المحددة غير موجودة.");

        if (visit.IsCancelled)
            throw new ValidationAppException("VisitId", "تم إلغاء هذه الزيارة بالفعل.");

        // زيارة اتعملت (ليها تدقيق) عمرها ما تتلغي — التقرير والتذاكر مربوطين بيها.
        if (visit.IsCompleted || visit.AuditId.HasValue)
            throw new ValidationAppException("VisitId", "لا يمكن حذف زيارة تم تنفيذها.");

        // 2026-10-09: a part of a «زيارة مجمّعة» is never cancelled alone — the whole occurrence is
        // (CancelVisitGroupCommand, from the group's row / page).
        if (visit.VisitGroupId.HasValue)
            throw new ValidationAppException("VisitId", "الزيارة دي جزء من زيارة مجمّعة — احذف الزيارة المجمّعة كلها من صفحتها.");

        var now = DateTime.UtcNow; // timestamp, not a calendar-date comparison (same as BaseEntity.CreatedAt)
        var userId = _currentUser.UserId;

        var toCancel = new List<Domain.Entities.Visit> { visit };
        var series = request.Scope == CancelVisitScope.ThisAndFollowing
                     && visit.RecurrenceType != RecurrenceType.None
                     && visit.RecurrenceGroupId.HasValue;

        if (series)
        {
            var groupId = visit.RecurrenceGroupId!.Value;
            toCancel = await _context.Visits
                .CancellableFrom(groupId, visit.ScheduledDate)
                .ToListAsync(cancellationToken);

            // وقف السلسلة: آخر يوم مسموح فيه بمناسبات = اليوم اللي قبل الزيارة دي، على كل صفوف
            // المجموعة (لو كانت متوقفة قبل كده عند تاريخ أبكر، نسيبه).
            var endDate = visit.ScheduledDate.AddDays(-1);
            var groupRows = await _context.Visits
                .Where(v => v.RecurrenceGroupId == groupId)
                .ToListAsync(cancellationToken);
            foreach (var row in groupRows)
            {
                if (row.RecurrenceEndDate is null || row.RecurrenceEndDate > endDate)
                    row.RecurrenceEndDate = endDate;
            }
        }

        foreach (var v in toCancel)
        {
            v.CancelledAt = now;
            v.CancelledByUserId = userId;
        }

        await _context.SaveChangesAsync(cancellationToken);

        // إشعار واحد لكل عملية (مش واحد لكل مناسبة). النص بيتخزن بالعربي — زي باقي الإشعارات.
        var date = visit.ScheduledDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var message = series && toCancel.Count > 1
            ? $"تم إلغاء زيارة {visit.Branch.Name} بتاريخ {date} وكل الزيارات المتكررة بعدها ({toCancel.Count} زيارات)"
            : $"تم إلغاء زيارة {visit.Branch.Name} بتاريخ {date}";
        await _notifications.NotifyAsync(visit.SupervisorId, message, NotificationEntityType.Visit, visit.Id, cancellationToken);

        return new CancelVisitResult { CancelledCount = toCancel.Count };
    }
}
