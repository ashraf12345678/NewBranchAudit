using System.Globalization;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Visits.Commands.VisitGroups;

/// <summary>
/// 2026-10-09: «تأجيل الجزء الناقص» — move one not-submitted part of an open «زيارة مجمّعة» to a new date
/// (today or later), optionally to another supervisor. The group stays open until every part is in. Also
/// the only way to edit a part (Visits/Edit sends parts to the group page). The controller checks that
/// NewSupervisorId is a Supervisor; who/when is recorded on the part (UpdatedAt/UpdatedBy) and the group
/// (RescheduledAt/RescheduledByUserId).
/// </summary>
public class RescheduleVisitGroupPartCommand : IRequest<Unit>
{
    public int VisitId { get; set; }
    public DateOnly NewDate { get; set; }

    /// <summary>Null/empty = same supervisor.</summary>
    public string? NewSupervisorId { get; set; }
}

public class RescheduleVisitGroupPartCommandHandler : IRequestHandler<RescheduleVisitGroupPartCommand, Unit>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationService _notifications;

    public RescheduleVisitGroupPartCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, INotificationService notifications)
    {
        _context = context;
        _currentUser = currentUser;
        _notifications = notifications;
    }

    public async Task<Unit> Handle(RescheduleVisitGroupPartCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId ?? throw new ValidationAppException("User", "المستخدم غير معروف.");

        var part = await _context.Visits
            .Include(v => v.VisitGroup!).ThenInclude(g => g.Branch)
            .Include(v => v.Template)
            .FirstOrDefaultAsync(v => v.Id == request.VisitId && v.VisitGroupId != null, cancellationToken)
            ?? throw new ValidationAppException("VisitId", "الجزء المحدد غير موجود.");
        var group = part.VisitGroup!;

        if (group.IsCancelled || part.IsCancelled)
            throw new ValidationAppException("VisitId", "تم إلغاء هذه الزيارة.");
        if (group.IsClosed)
            throw new ValidationAppException("VisitId", "تم إقفال هذه الزيارة المجمّعة بالفعل.");
        if (part.IsCompleted || part.AuditId.HasValue)
            throw new ValidationAppException("VisitId", "الجزء ده اتنفذ بالفعل.");
        if (request.NewDate == default || request.NewDate < AppClock.Today)
            throw new ValidationAppException("NewDate", "التاريخ الجديد لازم يكون النهارده أو بعده.");

        var newSupervisorId = string.IsNullOrWhiteSpace(request.NewSupervisorId) ? part.SupervisorId : request.NewSupervisorId;
        var supervisorChanged = newSupervisorId != part.SupervisorId;
        if (!supervisorChanged && request.NewDate == part.ScheduledDate)
            throw new ValidationAppException("NewDate", "مفيش تغيير — اختار تاريخ أو مفتش مختلف.");

        var now = DateTime.UtcNow;
        part.ScheduledDate = request.NewDate;
        part.SupervisorId = newSupervisorId;
        part.UpdatedAt = now;
        part.UpdatedBy = userId;
        group.RescheduledAt = now;
        group.RescheduledByUserId = userId;
        await _context.SaveChangesAsync(cancellationToken);

        var date = request.NewDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await _notifications.NotifyAsync(newSupervisorId,
            supervisorChanged
                ? $"تم تعيين جزء من زيارة مجمّعة لك: فرع {group.Branch.Name} — {part.Template.Name} — بتاريخ {date}"
                : $"تم تأجيل جزء {part.Template.Name} من الزيارة المجمّعة لفرع {group.Branch.Name} إلى {date}",
            NotificationEntityType.Visit, part.Id, cancellationToken);
        return Unit.Value;
    }
}
