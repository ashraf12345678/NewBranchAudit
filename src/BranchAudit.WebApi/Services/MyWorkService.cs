using BranchAudit.WebApi.Authorization;
using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Tasks;
using BranchAudit.WebApi.Localization;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Builds the unified "مهامي" inbox (2026-09-26): a live query over three existing sources, all
/// scoped to the one user passed in —
///   1. WorkTasks assigned to them that are still Pending;
///   2. tickets they are the Handler of (ITicketHandlerService — same rule as CanResolveTicket)
///      that are still active: not Resolved (waiting for QualityManager), Closed or Rejected —
///      i.e. Open / InProgress / Reopened (the app's own "still open" set minus Resolved);
///   3. upcoming visits assigned to them (VisitQueries.UpcomingFor — the app's existing rule).
/// Sorted soonest first by due/visit date; items without one fall back to their creation date;
/// ties broken by creation time, then type, then id, so the order is deterministic.
/// </summary>
public interface IMyWorkService
{
    Task<List<MyWorkItemViewModel>> GetItemsAsync(ApplicationUser user, CancellationToken cancellationToken = default);

    /// <summary>
    /// 2026-09-29: how many items GetItemsAsync would return — the sidebar's "المهام" badge on every
    /// page. Same three predicates, counted in SQL; skips the recurring-visit top-up (a write) so a
    /// page load stays read-only — the count can lag by visits the next top-up would create.
    /// </summary>
    Task<int> CountAsync(ApplicationUser user, CancellationToken cancellationToken = default);

    /// <summary>2026-10-12: the same counts split by type (read-only) — the board's «عندك كمان: …» strip.</summary>
    Task<MyWorkCounts> CountByTypeAsync(ApplicationUser user, CancellationToken cancellationToken = default);
}

public sealed record MyWorkCounts(int Tasks, int Tickets, int Visits, int Assessments);

public class MyWorkService : IMyWorkService
{
    private readonly IApplicationDbContext _context;
    private readonly ITicketHandlerService _ticketHandlers;
    private readonly IVisitRecurrenceService _visitTopUp;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAssessmentAssignmentService _assessmentTopUp;
    private readonly IAssessmentAttemptService _assessmentAttempts;
    private readonly IPermissionService _permissions;

    public MyWorkService(IApplicationDbContext context, ITicketHandlerService ticketHandlers,
        IVisitRecurrenceService visitTopUp, UserManager<ApplicationUser> userManager,
        IAssessmentAssignmentService assessmentTopUp, IAssessmentAttemptService assessmentAttempts, IPermissionService permissions)
    {
        _context = context;
        _ticketHandlers = ticketHandlers;
        _visitTopUp = visitTopUp;
        _userManager = userManager;
        _assessmentTopUp = assessmentTopUp;
        _assessmentAttempts = assessmentAttempts;
        _permissions = permissions;
    }

    public async Task<List<MyWorkItemViewModel>> GetItemsAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        var today = AppClock.Today;
        var items = new List<MyWorkItemViewModel>();

        // 1) open tasks (2026-10-12: Pending or InProgress, not archived — WorkTaskQueries.OpenTasks)
        var tasks = await _context.WorkTasks
            .Include(t => t.Branch)
            .Where(t => t.AssignedToUserId == user.Id)
            .OpenTasks()
            .ToListAsync(cancellationToken);
        // 2026-10-12: for the restyled list view's chips («فيها مرفقات») — attachments are batch-level.
        var taskBatchIds = tasks.Where(t => t.BatchId.HasValue).Select(t => t.BatchId!.Value).Distinct().ToList();
        var batchesWithFiles = taskBatchIds.Count == 0
            ? new HashSet<Guid>()
            : (await _context.TaskAttachments.Where(a => a.IsActive && taskBatchIds.Contains(a.BatchId))
                .Select(a => a.BatchId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var senderIds = tasks.Select(t => t.CreatedByUserId).Distinct().ToList();
        var senderNames = senderIds.Count == 0
            ? new Dictionary<string, string>()
            : await _userManager.Users
                .Where(u => senderIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
        items.AddRange(tasks.Select(t => new MyWorkItemViewModel
        {
            Type = NotificationEntityType.Task,
            Id = t.Id,
            Title = t.Title,
            Description = t.Description,
            Meta = t.Branch is not null ? UiText.T("مهمة لفرع {0}", UiLanguage.Pick(t.Branch.Name, t.Branch.NameEn))
                : t.CreatedByUserId == t.AssignedToUserId ? UiText.T("مهمة شخصية") : UiText.T("مهمة من مدير القسم"),
            DueDate = t.DueDate,
            CreatedAt = t.CreatedAt,
            IsOverdue = t.DueDate.HasValue && t.DueDate.Value < today,
            IsToday = t.DueDate == today,
            BranchId = t.BranchId,
            SenderName = senderNames.GetValueOrDefault(t.CreatedByUserId),
            TaskStatus = t.Status,
            FromAudit = t.SourceAuditAnswerId.HasValue,
            HasAttachments = t.BatchId.HasValue && batchesWithFiles.Contains(t.BatchId.Value)
        }));

        // 2) active tickets this user is the Handler of.
        // 2026-10-07: never for the MaintenanceManager — it has no ticket pages (works through work orders).
        // 2026-10-09 (positions plan, phase 2): ticket items only for holders of ResolveTickets (was "not the
        // MaintenanceManager role" — the MaintenanceManager position does not hold it).
        var seesTickets = await _permissions.UserHoldsAsync(user, Policies.ResolveTickets, cancellationToken);
        var handled = await _ticketHandlers.WhereHandledByAsync(_context.Tickets, user);
        if (!seesTickets)
            handled = handled.Where(t => false);
        var tickets = await handled
            .Where(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .Select(t => new
            {
                t.Id,
                t.Description,
                t.DueDate,
                t.CreatedAt,
                t.Status,
                t.Severity,
                t.BranchId,
                t.AssignedToDepartmentId,
                TypeName = (UiLanguage.IsEnglish && t.TicketType.NameEn != null ? t.TicketType.NameEn : t.TicketType.Name),
                BranchName = (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name),
                DepartmentName = t.AssignedToDepartment != null
                    ? (UiLanguage.IsEnglish && t.AssignedToDepartment.NameEn != null ? t.AssignedToDepartment.NameEn : t.AssignedToDepartment.Name)
                    : null,
                ReopenReason = t.Status == TicketStatus.Reopened
                    ? t.StatusLogs.Where(l => l.Status == TicketStatus.Reopened)
                        .OrderByDescending(l => l.ChangedAt).ThenByDescending(l => l.Id)
                        .Select(l => l.Notes).FirstOrDefault()
                    : null
            })
            .ToListAsync(cancellationToken);
        items.AddRange(tickets.Select(t =>
        {
            DateOnly? due = t.DueDate.HasValue ? DateOnly.FromDateTime(t.DueDate.Value) : null;
            return new MyWorkItemViewModel
            {
                Type = NotificationEntityType.Ticket,
                Id = t.Id,
                Title = UiText.T("تذكرة #{0} — {1}", t.Id, t.TypeName),
                Description = t.Description,
                Meta = UiText.T("فرع {0}", t.BranchName) + $" · {(t.Status == TicketStatus.Reopened ? UiText.T("أعيد فتحها") : t.Status == TicketStatus.InProgress ? UiText.T("قيد التنفيذ") : UiText.T("مفتوحة"))}",
                DueDate = due,
                CreatedAt = t.CreatedAt,
                IsOverdue = due.HasValue && due.Value < today,
                IsToday = due == today,
                TicketStatus = t.Status,
                Severity = t.Severity,
                BranchId = t.BranchId,
                AssignedToDepartmentId = t.AssignedToDepartmentId,
                DepartmentName = t.DepartmentName,
                ReopenReason = t.ReopenReason
            };
        }));

        // 3) upcoming visits (only supervisors are ever assigned visits)
        if (await _permissions.UserHoldsAsync(user, Policies.SubmitVisits, cancellationToken)) // 2026-10-09: was the Supervisor role
        {
            // same lazy top-up the supervisor's own visit pages run before reading upcoming visits
            await _visitTopUp.TopUpRecurringVisitsAsync();

            var visits = await _context.Visits
                .UpcomingFor(user.Id, today)
                .Select(v => new { v.Id, v.ScheduledDate, v.CreatedAt, BranchName = (UiLanguage.IsEnglish && v.Branch.NameEn != null ? v.Branch.NameEn : v.Branch.Name), TemplateName = (UiLanguage.IsEnglish && v.Template.NameEn != null ? v.Template.NameEn : v.Template.Name) })
                .ToListAsync(cancellationToken);
            items.AddRange(visits.Select(v => new MyWorkItemViewModel
            {
                Type = NotificationEntityType.Visit,
                Id = v.Id,
                Title = UiText.T("زيارة فرع {0}", v.BranchName),
                Description = v.TemplateName,
                Meta = v.ScheduledDate == today ? UiText.T("مستحقة اليوم") : UiText.T("زيارة مجدولة"),
                DueDate = v.ScheduledDate,
                CreatedAt = v.CreatedAt,
                IsToday = v.ScheduledDate == today
            }));
        }

        // 4) 2026-10-02: exams assigned to this user that are open and available now (any role that has
        // assignments — today only Branch Managers). Same lazy work as the exam pages first: grade
        // attempts past their deadline, top up recurring series, send due reminders. Waiting for the
        // QM's release = nothing to do → not listed.
        if (await _context.AssessmentAssignments.AnyAsync(a => a.AssignedToUserId == user.Id && a.CancelledAt == null, cancellationToken))
        {
            await _assessmentAttempts.FinalizeExpiredAsync(user.Id, null, cancellationToken);
            await _assessmentTopUp.TopUpAsync(user.Id, cancellationToken);
            var now = DateTime.UtcNow;
            foreach (var p in await AssessmentProgress.ForUserAsync(_context, user.Id, cancellationToken))
            {
                var state = p.State(today, now);
                if (state is not (AssignmentState.NotStarted or AssignmentState.InProgress or AssignmentState.FailedCanRetry)) continue;
                var parts = new List<string> { UiText.T("{0} سؤال", p.QuestionCount) };
                if (p.TimeLimitMinutes is int minutes) parts.Add(UiText.T("{0} دقيقة", minutes));
                if (state == AssignmentState.InProgress) parts.Add(UiText.T("جاري"));
                if (state == AssignmentState.FailedCanRetry) parts.Add(UiText.T("تقدر تعيد المحاولة"));
                items.Add(new MyWorkItemViewModel
                {
                    Type = NotificationEntityType.AssessmentAssignment,
                    Id = p.Id,
                    Title = UiText.T("امتحان: {0}", p.ExamName),
                    Meta = string.Join(" · ", parts),
                    DueDate = p.DueDate,
                    CreatedAt = p.CreatedAt,
                    IsOverdue = p.DueDate < today,
                    IsToday = p.DueDate == today,
                    AssessmentInProgress = state == AssignmentState.InProgress
                });
            }
        }

        return items
            .OrderBy(i => i.DueDate ?? DateOnly.FromDateTime(i.CreatedAt))
            .ThenBy(i => i.CreatedAt)
            .ThenBy(i => i.Type)
            .ThenBy(i => i.Id)
            .ToList();
    }

    public async Task<int> CountAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        var c = await CountByTypeAsync(user, cancellationToken);
        return c.Tasks + c.Tickets + c.Visits + c.Assessments;
    }

    public async Task<MyWorkCounts> CountByTypeAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        var tasks = await _context.WorkTasks.Where(t => t.AssignedToUserId == user.Id).OpenTasks().CountAsync(cancellationToken);

        // 2026-10-07: no ticket items for the MaintenanceManager (same rule as GetItemsAsync).
        var handled = await _ticketHandlers.WhereHandledByAsync(_context.Tickets, user);
        if (!await _permissions.UserHoldsAsync(user, Policies.ResolveTickets, cancellationToken))
            handled = handled.Where(t => false);
        var tickets = await handled
            .CountAsync(t => t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected, cancellationToken);

        var visits = 0;
        if (await _permissions.UserHoldsAsync(user, Policies.SubmitVisits, cancellationToken)) // 2026-10-09: was the Supervisor role
            visits = await _context.Visits.UpcomingFor(user.Id, AppClock.Today).CountAsync(cancellationToken);

        // 2026-10-02: open, available exams not waiting for the QM's release (same set as GetItemsAsync,
        // read-only: no auto-submit/top-up here).
        var today = AppClock.Today;
        var assessments = await _context.AssessmentAssignments.Open()
            .CountAsync(a => a.AssignedToUserId == user.Id && a.AvailableFrom <= today
                && !a.Attempts.Any(t => t.SubmittedAt != null && t.ResultReleasedAt == null), cancellationToken);

        return new MyWorkCounts(tasks, tickets, visits, assessments);
    }
}
