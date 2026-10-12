using BranchAudit.Domain.Permissions;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Visits.Commands.VisitGroups;

/// <summary>
/// 2026-10-09: «إقفال بالأجزاء المكتملة» — a QualityManager closes a «ناقصة» group (date passed with a
/// part not submitted) using its submitted parts only: the missing parts are cancelled and the combined
/// result (GroupVisitScoring) is stored flagged partial, with who/when. Needs at least one submitted part.
/// </summary>
public class CloseVisitGroupCommand : IRequest<Unit>
{
    public int VisitGroupId { get; set; }
}

public class CloseVisitGroupCommandHandler : IRequestHandler<CloseVisitGroupCommand, Unit>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationService _notifications;

    public CloseVisitGroupCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, INotificationService notifications)
    {
        _context = context;
        _currentUser = currentUser;
        _notifications = notifications;
    }

    public async Task<Unit> Handle(CloseVisitGroupCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId ?? throw new ValidationAppException("User", "المستخدم غير معروف.");

        // Serializable: a supervisor submitting a missing part between the check and the close is blocked.
        await using var transaction = await _context.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);

        var group = await _context.VisitGroups
            .Include(g => g.Branch)
            .Include(g => g.Parts)
            .FirstOrDefaultAsync(g => g.Id == request.VisitGroupId, cancellationToken)
            ?? throw new ValidationAppException("VisitGroupId", "الزيارة المحددة غير موجودة.");

        if (group.IsCancelled)
            throw new ValidationAppException("VisitGroupId", "تم إلغاء هذه الزيارة.");
        if (group.IsClosed)
            throw new ValidationAppException("VisitGroupId", "تم إقفال هذه الزيارة المجمّعة بالفعل.");
        if (!VisitGroupRules.IsIncomplete(group, AppClock.Today))
            throw new ValidationAppException("VisitGroupId", "الإقفال بالأجزاء المكتملة متاح بس للزيارة الناقصة (فات تاريخها وفيه جزء لم يُنفَّذ).");
        if (!group.Parts.Any(p => p.CancelledAt == null && p.IsCompleted && p.AuditId.HasValue))
            throw new ValidationAppException("VisitGroupId", "لازم يكون فيه جزء واحد مكتمل على الأقل عشان تقفل الزيارة.");

        await VisitGroupResults.ClosePartialAsync(_context, group, userId, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await _notifications.NotifyPermissionHoldersAsync(PermissionCatalog.DecideVisitGroups, VisitGroupResults.ResultMessage(group),
            NotificationEntityType.VisitGroup, group.Id, excludeUserId: userId, cancellationToken);
        return Unit.Value;
    }
}
