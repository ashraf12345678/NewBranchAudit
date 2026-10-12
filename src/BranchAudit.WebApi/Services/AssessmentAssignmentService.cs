using BranchAudit.WebApi.Authorization;
using BranchAudit.Application.Assessments;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public sealed record AssignResult(int Created, int Skipped, string? Error);

/// <summary>
/// 2026-10-02: Employee Assessments — assigning exams, and the lazy "background" work that this app
/// does on read instead of with a job host (same pattern as IVisitRecurrenceService):
///   • recurrence: when the latest occurrence of a user's recurring series is completed or its due
///     date has passed, the next one is created (due = previous due + period, skipping periods that
///     are already in the past; it opens the day after the previous due date). A cancelled latest
///     occurrence or an archived exam stops the series.
///   • reminders: an open, available assignment with reminders on, due within 2 days (or already
///     late) and never reminded gets ONE notification (ReminderSentAt).
/// TopUpAsync runs both; it's called by «تقييماتي», the exam pages, «مهامي»/BranchHome (through
/// MyWorkService) and the QM results page.
/// </summary>
public interface IAssessmentAssignmentService
{
    Task<AssignResult> AssignAsync(int assessmentId, bool allManagers, IReadOnlyCollection<string> userIds, DateOnly? dueDate,
        AssessmentRecurrence recurrence, bool reminderEnabled, string assignedByUserId, CancellationToken ct = default);

    Task<AssessmentAssignViewModel?> BuildAssignModalAsync(int assessmentId, string returnUrl, CancellationToken ct = default);

    /// <summary>Recurrence top-up + due reminders — for one user, or everyone when null.</summary>
    Task TopUpAsync(string? userId = null, CancellationToken ct = default);

    /// <summary>Active Branch Managers that have a branch (the only assignable users for now).</summary>
    Task<List<ApplicationUser>> AssignableUsersAsync();
}

public class AssessmentAssignmentService : IAssessmentAssignmentService
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly INotificationService _notifications;
    private readonly IAssessmentSuggestionService _suggestions;
    private readonly ILogger<AssessmentAssignmentService> _logger;

    public AssessmentAssignmentService(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        INotificationService notifications, IAssessmentSuggestionService suggestions, ILogger<AssessmentAssignmentService> logger)
    {
        _context = context;
        _userManager = userManager;
        _notifications = notifications;
        _suggestions = suggestions;
        _logger = logger;
    }

    public async Task<List<ApplicationUser>> AssignableUsersAsync() =>
        // 2026-10-09 (positions plan, phase 2): exam takers = holders of TakeAssessments with a branch (was the BranchManager role).
        (await PermissionHolders.UsersAsync(_context, _userManager, Policies.TakeAssessments))
            .Where(u => u.IsActive && u.ManagedBranchId != null)
            .ToList();

    public async Task<AssignResult> AssignAsync(int assessmentId, bool allManagers, IReadOnlyCollection<string> userIds, DateOnly? dueDate,
        AssessmentRecurrence recurrence, bool reminderEnabled, string assignedByUserId, CancellationToken ct = default)
    {
        var exam = await _context.Assessments.FirstOrDefaultAsync(a => a.Id == assessmentId, ct);
        if (exam is null) return new AssignResult(0, 0, UiText.T("الامتحان غير موجود."));
        if (exam.Status != AssessmentStatus.Published) return new AssignResult(0, 0, UiText.T("لازم تنشر الامتحان الأول قبل ما تسنده."));

        var today = AppClock.Today;
        if (dueDate is not { } due) return new AssignResult(0, 0, UiText.T("حدد آخر ميعاد."));
        if (due < today) return new AssignResult(0, 0, UiText.T("آخر ميعاد لازم يكون النهارده أو بعد كده."));

        var candidates = (await AssignableUsersAsync()).ToDictionary(u => u.Id);
        List<ApplicationUser> targets;
        if (allManagers)
        {
            targets = candidates.Values.ToList();
        }
        else
        {
            var wanted = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
            // a forged / stale id (not an active branch manager with a branch) rejects the whole request
            if (wanted.Any(id => !candidates.ContainsKey(id)))
                return new AssignResult(0, 0, UiText.T("فيه مدير فرع في الاختيار مش متاح للإسناد."));
            targets = wanted.Select(id => candidates[id]).ToList();
        }
        if (targets.Count == 0) return new AssignResult(0, 0, UiText.T("اختار مدير فرع واحد على الأقل."));

        // Skip users who already have an OPEN assignment of this exam (not completed, not cancelled).
        var targetIds = targets.Select(t => t.Id).ToList();
        var alreadyOpen = (await _context.AssessmentAssignments.Open()
                .Where(a => a.AssessmentId == assessmentId && targetIds.Contains(a.AssignedToUserId))
                .Select(a => a.AssignedToUserId)
                .ToListAsync(ct))
            .ToHashSet();
        var fresh = targets.Where(t => !alreadyOpen.Contains(t.Id)).ToList();
        if (fresh.Count == 0)
            return new AssignResult(0, alreadyOpen.Count, UiText.T("كل المختارين عندهم الامتحان ده مفتوح بالفعل."));

        Guid? groupId = recurrence == AssessmentRecurrence.None ? null : Guid.NewGuid();
        var created = fresh.Select(u => new AssessmentAssignment
        {
            AssessmentId = assessmentId,
            AssignedToUserId = u.Id,
            BranchIdSnapshot = u.ManagedBranchId,
            AssignedByUserId = assignedByUserId,
            DueDate = due,
            AvailableFrom = today,
            Recurrence = recurrence,
            RecurrenceGroupId = groupId,
            ReminderEnabled = reminderEnabled
        }).ToList();
        _context.AssessmentAssignments.AddRange(created);
        await _context.SaveChangesAsync(ct);

        // Stored notification text stays Arabic (it's read later in whatever language the reader uses).
        var message = $"اتسندلك امتحان جديد: {exam.Name} — مطلوب قبل {due:yyyy-MM-dd}";
        await _notifications.NotifyManyAsync(created.Select(a => (a.AssignedToUserId, message, a.Id)).ToList(),
            NotificationEntityType.AssessmentAssignment, ct);

        return new AssignResult(created.Count, alreadyOpen.Count, null);
    }

    public async Task<AssessmentAssignViewModel?> BuildAssignModalAsync(int assessmentId, string returnUrl, CancellationToken ct = default)
    {
        var exam = await _context.Assessments.AsNoTracking()
            .Where(a => a.Id == assessmentId)
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.NameEn,
                a.Status,
                a.TimeLimitMinutes,
                FixedCount = a.FixedQuestions.Count(),
                RuleSum = a.CategoryRules.Sum(r => (int?)r.Count) ?? 0
            })
            .FirstOrDefaultAsync(ct);
        if (exam is null) return null;

        var users = await AssignableUsersAsync();
        var branchIds = users.Select(u => u.ManagedBranchId!.Value).Distinct().ToList();
        var branchNames = await _context.Branches.Where(b => branchIds.Contains(b.Id))
            .Select(b => new { b.Id, Name = UiLanguage.IsEnglish && b.NameEn != null ? b.NameEn : b.Name })
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var openUserIds = (await _context.AssessmentAssignments.Open()
                .Where(a => a.AssessmentId == assessmentId)
                .Select(a => a.AssignedToUserId)
                .ToListAsync(ct))
            .ToHashSet();

        // Section 6: managers of branches weak in the exam's linked audit categories → «مقترحين».
        var names = await _suggestions.RelatedNamesForExamAsync(assessmentId, ct);
        var weak = await _suggestions.WeakBranchesAsync(names, ct);
        var weakBranchIds = weak.Values.SelectMany(w => w).Select(w => w.BranchId).ToHashSet();

        return new AssessmentAssignViewModel
        {
            AssessmentId = exam.Id,
            AssessmentName = UiLanguage.Pick(exam.Name, exam.NameEn),
            QuestionCount = exam.FixedCount + exam.RuleSum,
            TimeLimitMinutes = exam.TimeLimitMinutes,
            IsPublished = exam.Status == AssessmentStatus.Published,
            DefaultDueDate = AppClock.Today.AddDays(14),
            ReturnUrl = returnUrl,
            SuggestionHint = weak.Count == 0 ? null
                : UiText.T("مقترحين لأنهم بيقعوا في «{0}» في الزيارات", string.Join("، ", weak.Keys)),
            Managers = users
                .Select(u => new AssignableManagerOption
                {
                    UserId = u.Id,
                    FullName = u.FullName,
                    BranchName = branchNames.GetValueOrDefault(u.ManagedBranchId!.Value) ?? string.Empty,
                    IsSuggested = weakBranchIds.Contains(u.ManagedBranchId!.Value),
                    HasOpenAssignment = openUserIds.Contains(u.Id)
                })
                .OrderByDescending(m => m.IsSuggested)
                .ThenBy(m => m.BranchName)
                .ToList()
        };
    }

    public async Task TopUpAsync(string? userId = null, CancellationToken ct = default)
    {
        try
        {
            await TopUpRecurrenceAsync(userId, ct);
            await SendDueRemindersAsync(userId, ct);
        }
        catch (Exception ex)
        {
            // Lazy housekeeping must never break the page that triggered it.
            _logger.LogError(ex, "Assessment top-up failed (user {UserId})", userId ?? "*");
        }
    }

    private async Task TopUpRecurrenceAsync(string? userId, CancellationToken ct)
    {
        var today = AppClock.Today;
        var all = _context.AssessmentAssignments.AsQueryable();
        var scope = userId is null ? all : all.Where(a => a.AssignedToUserId == userId);

        // Latest occurrence of each (series, user) that needs a successor.
        var latest = await scope
            .Where(a => a.RecurrenceGroupId != null && a.Recurrence != AssessmentRecurrence.None
                && !all.Any(b => b.RecurrenceGroupId == a.RecurrenceGroupId && b.AssignedToUserId == a.AssignedToUserId
                    && (b.DueDate > a.DueDate || (b.DueDate == a.DueDate && b.Id > a.Id))))
            .Where(a => a.CancelledAt == null && a.Assessment.Status != AssessmentStatus.Archived)
            .Where(a => a.DueDate < today
                || a.Attempts.Any(t => t.SubmittedAt != null && t.Passed)
                || a.Attempts.Count(t => t.SubmittedAt != null) >= a.Assessment.MaxAttempts)
            .Select(a => new
            {
                a.AssessmentId,
                a.AssignedToUserId,
                a.AssignedByUserId,
                a.DueDate,
                a.Recurrence,
                a.RecurrenceGroupId,
                a.ReminderEnabled
            })
            .ToListAsync(ct);
        if (latest.Count == 0) return;

        // The series follows the user, who must still be an active branch manager with a branch.
        var users = (await AssignableUsersAsync()).ToDictionary(u => u.Id);
        foreach (var a in latest)
        {
            if (!users.TryGetValue(a.AssignedToUserId, out var user)) continue;
            var months = AssessmentRules.PeriodMonths(a.Recurrence);
            if (months == 0) continue;

            var previousDue = a.DueDate;
            var nextDue = a.DueDate.AddMonths(months);
            while (nextDue < today) // missed whole periods are skipped, not created as a backlog
            {
                previousDue = nextDue;
                nextDue = nextDue.AddMonths(months);
            }

            _context.AssessmentAssignments.Add(new AssessmentAssignment
            {
                AssessmentId = a.AssessmentId,
                AssignedToUserId = a.AssignedToUserId,
                BranchIdSnapshot = user.ManagedBranchId,
                AssignedByUserId = a.AssignedByUserId,
                DueDate = nextDue,
                AvailableFrom = previousDue.AddDays(1),
                Recurrence = a.Recurrence,
                RecurrenceGroupId = a.RecurrenceGroupId,
                ReminderEnabled = a.ReminderEnabled
            });
        }

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // A concurrent request created the same occurrence (unique series/user/date index).
            _logger.LogInformation(ex, "Assessment recurrence top-up raced with another request; dropped duplicates");
            foreach (var entry in ((DbContext)_context).ChangeTracker.Entries<AssessmentAssignment>().Where(e => e.State == EntityState.Added).ToList())
                entry.State = EntityState.Detached;
        }
    }

    private async Task SendDueRemindersAsync(string? userId, CancellationToken ct)
    {
        var today = AppClock.Today;
        var soon = today.AddDays(AssessmentRules.SoonDays);
        var query = _context.AssessmentAssignments.Open()
            .Where(a => a.ReminderEnabled && a.ReminderSentAt == null && a.AvailableFrom <= today && a.DueDate <= soon);
        if (userId is not null) query = query.Where(a => a.AssignedToUserId == userId);

        var due = await query.Include(a => a.Assessment).ToListAsync(ct);
        if (due.Count == 0) return;

        var now = DateTime.UtcNow;
        foreach (var a in due) a.ReminderSentAt = now;
        await _context.SaveChangesAsync(ct);

        await _notifications.NotifyManyAsync(
            due.Select(a => (a.AssignedToUserId, ReminderMessage(a.Assessment.Name, a.DueDate), a.Id)).ToList(),
            NotificationEntityType.AssessmentAssignment, ct);
    }

    /// <summary>Stored (Arabic) reminder text — shared with the QM's «تذكير» button.</summary>
    public static string ReminderMessage(string examName, DateOnly dueDate) =>
        dueDate < AppClock.Today
            ? $"تذكير: امتحان «{examName}» عدّى ميعاده ({dueDate:yyyy-MM-dd}) ولسه مطلوب منك"
            : $"تذكير: امتحان «{examName}» مطلوب قبل {dueDate:yyyy-MM-dd}";
}
