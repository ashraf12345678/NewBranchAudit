using System.Globalization;
using BranchAudit.Application.Common.Exceptions;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Visits.Commands.VisitGroups;

/// <summary>
/// 2026-10-09: schedule a «زيارة مجمّعة» (Visits/Index modal, «زيارة مجمّعة؟ نعم»). One branch + date
/// (+ optional recurrence, the group recurring as a unit) and at least 2 rows «القالب ← المفتش». The
/// controller checks that every SupervisorId really is a Supervisor (Identity lives outside Application);
/// everything else is checked here — the validator first, then the handler again (VisitGroupRules.ValidateRows).
/// </summary>
public class CreateVisitGroupCommand : IRequest<int>
{
    public int BranchId { get; set; }
    public DateOnly ScheduledDate { get; set; }
    public RecurrenceType RecurrenceType { get; set; } = RecurrenceType.None;
    public List<VisitGroupRow> Rows { get; set; } = new();
}

public class CreateVisitGroupCommandValidator : AbstractValidator<CreateVisitGroupCommand>
{
    public CreateVisitGroupCommandValidator()
    {
        RuleFor(x => x.BranchId).GreaterThan(0).WithMessage("لازم تختار الفرع.");
        RuleFor(x => x.ScheduledDate).NotEqual(default(DateOnly)).WithMessage("لازم تختار التاريخ.");
        RuleFor(x => x.RecurrenceType).IsInEnum();
        RuleFor(x => x.Rows)
            .Must(rows => VisitGroupRules.ValidateRows(rows) is null)
            .WithMessage(x => VisitGroupRules.ValidateRows(x.Rows) ?? string.Empty);
    }
}

public class CreateVisitGroupCommandHandler : IRequestHandler<CreateVisitGroupCommand, int>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationService _notifications;

    public CreateVisitGroupCommandHandler(IApplicationDbContext context, ICurrentUserService currentUser, INotificationService notifications)
    {
        _context = context;
        _currentUser = currentUser;
        _notifications = notifications;
    }

    public async Task<int> Handle(CreateVisitGroupCommand request, CancellationToken cancellationToken)
    {
        // Defense in depth: the same row rules as the validator, on the handler's own input.
        if (VisitGroupRules.ValidateRows(request.Rows) is { } rowsError)
            throw new ValidationAppException("Rows", rowsError);

        var branch = await _context.Branches.FirstOrDefaultAsync(b => b.Id == request.BranchId && b.IsActive, cancellationToken)
            ?? throw new ValidationAppException("BranchId", "الفرع المحدد غير صالح أو غير نشط.");

        var templateIds = request.Rows.Select(r => r.TemplateId).ToList();
        var templates = await _context.AuditTemplates
            .Where(t => templateIds.Contains(t.Id) && t.IsActive)
            .ToDictionaryAsync(t => t.Id, t => t.Name, cancellationToken);
        if (templates.Count != templateIds.Count)
            throw new ValidationAppException("Rows", "القالب المحدد غير صالح أو غير نشط.");

        var first = VisitGroupRules.AddSeries(_context, branch.Id, request.ScheduledDate, _currentUser.UserId ?? string.Empty,
            request.RecurrenceType, request.Rows);
        await _context.SaveChangesAsync(cancellationToken);

        // One notification per supervisor (not per row / occurrence), pointing at their first part.
        var date = request.ScheduledDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var recurrenceText = request.RecurrenceType switch
        {
            RecurrenceType.Weekly => " (متكررة أسبوعيًا)",
            RecurrenceType.Monthly => " (متكررة شهريًا)",
            _ => string.Empty
        };
        foreach (var bySupervisor in first.Parts.GroupBy(p => p.SupervisorId))
        {
            var names = string.Join("، ", bySupervisor.Select(p => templates[p.TemplateId]));
            await _notifications.NotifyAsync(bySupervisor.Key,
                $"تم جدولة زيارة مجمّعة لك: فرع {branch.Name} — {names} — بتاريخ {date}{recurrenceText}",
                NotificationEntityType.Visit, bySupervisor.First().Id, cancellationToken);
        }

        return first.Id;
    }
}
