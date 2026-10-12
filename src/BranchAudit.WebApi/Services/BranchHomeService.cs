using System.Security.Claims;
using BranchAudit.Application.Audits;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Tickets;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Controllers;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>
/// Builds the Branch Manager's home page (Dashboard/BranchHome, 2026-10-02 redesign). The branch is
/// always the caller's own ManagedBranchId. A fixed number of queries, whatever the data size —
/// every one scoped to this branch / this user:
///   «مطلوب منك النهارده» = IMyWorkService.GetItemsAsync (the «مهامي» source, no second inbox query),
///   re-ordered by priority; scores/rank/categories/recurring items use scored audits only
///   (AuditRules.Scored); the next-escalation hint uses TicketSeverityRules (same as audit submit).
/// </summary>
public interface IBranchHomeService
{
    Task<BranchHomeViewModel> BuildAsync(ApplicationUser user, ClaimsPrincipal principal, IUrlHelper url, CancellationToken cancellationToken = default);
}

public class BranchHomeService : IBranchHomeService
{
    public const int MaxTodoItems = 6;
    private const int RecentAuditsForRecurring = 5;
    private const int MinFailuresForRecurring = 2;
    private const int MaxRecurringItems = 5;
    private const int SoonDays = 2;

    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IMyWorkService _myWork;
    private readonly IBranchAccessService _branchAccess;
    private readonly IAuthorizationService _authorization;
    private readonly IAssessmentReadService _assessments;
    private readonly IPermissionService _permissions;
    private readonly IHierarchyResolver _hierarchy;

    public BranchHomeService(IApplicationDbContext context, UserManager<ApplicationUser> userManager, IMyWorkService myWork,
        IBranchAccessService branchAccess, IAuthorizationService authorization, IAssessmentReadService assessments,
        IPermissionService permissions, IHierarchyResolver hierarchy)
    {
        _assessments = assessments;
        _context = context;
        _userManager = userManager;
        _myWork = myWork;
        _branchAccess = branchAccess;
        _authorization = authorization;
        _permissions = permissions;
        _hierarchy = hierarchy;
    }

    public async Task<BranchHomeViewModel> BuildAsync(ApplicationUser user, ClaimsPrincipal principal, IUrlHelper url, CancellationToken ct = default)
    {
        if (user.ManagedBranchId is not int branchId)
            return new BranchHomeViewModel { HasBranch = false };

        var branch = await _context.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct);
        if (branch is null)
            return new BranchHomeViewModel { HasBranch = false };

        var today = AppClock.Today;
        var now = AppClock.Now;

        var vm = new BranchHomeViewModel
        {
            HasBranch = true,
            BranchId = branch.Id,
            BranchName = UiLanguage.Pick(branch.Name, branch.NameEn),
            FirstName = (user.FullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty,
            IsMorning = now.Hour < 12,
            CanCreateTickets = (await _authorization.AuthorizeAsync(principal, Policies.CreateTickets)).Succeeded,
            // Audit lists/reports need ViewExecutiveDashboard (branch profile); a BranchManager has none.
            AuditHistoryUrl = (await _authorization.AuthorizeAsync(principal, Policies.ViewExecutiveDashboard)).Succeeded
                ? url.Action("Branch", "Dashboard", new { id = branch.Id })
                : null
        };

        // ---- «مهامي» items → «مطلوب منك النهارده» + task KPI + weekly progress ----
        var inbox = await _myWork.GetItemsAsync(user, ct);
        var tasks = inbox.Where(i => i.Type == NotificationEntityType.Task).ToList();
        vm.PendingTasksCount = tasks.Count;
        vm.TasksDueTodayCount = tasks.Count(t => t.IsToday);

        // 2026-10-10 (positions plan, phase 5): the «فروعه» branches the user resolves tickets for.
        var actorBranchIds = await _hierarchy.ActorBranchIdsAsync(user, Policies.ResolveTickets);
        var todo = BuildTodo(inbox, today, url, actorBranchIds, user.ManagedDepartmentId);
        vm.TodoTotal = todo.Count;
        vm.Todo = todo.Take(MaxTodoItems).ToList();

        var weekStartUtc = AppClock.StartOfDayUtc(AppClock.WeekStart);
        var resolvedThisWeek = await _context.TicketStatusLogs
            .Where(l => l.Status == TicketStatus.Resolved && l.ChangedById == user.Id && l.ChangedAt >= weekStartUtc)
            .Select(l => l.TicketId).Distinct().CountAsync(ct);
        var tasksDoneThisWeek = await _context.WorkTasks
            .CountAsync(t => t.AssignedToUserId == user.Id && t.Status == WorkTaskStatus.Done && t.CompletedAt >= weekStartUtc, ct);
        vm.WeekDone = resolvedThisWeek + tasksDoneThisWeek;
        // exams aren't part of the weekly ticket/task progress (WeekDone doesn't count them either)
        vm.WeekTotal = vm.WeekDone + inbox.Count(i => i.Type is NotificationEntityType.Task or NotificationEntityType.Ticket);

        // 2026-10-02: «تقييماتي» card (MyWorkService above already graded expired attempts and topped up).
        if ((await _authorization.AuthorizeAsync(principal, Policies.TakeAssessments)).Succeeded)
            vm.Assessments = await _assessments.BuildHomeCardAsync(user.Id, ct);

        // ---- scores: last 5 scored audits (hero, delta, categories, recurring dots) ----
        // 2026-10-09: ScoredResults — a closed «زيارة مجمّعة» is one result (combined score); its categories and
        // recurring items come from its scored parts' audits (ScoredResults.AuditIdsAsync).
        var recentAudits = await ScoredResults.Of(_context)
            .Where(a => a.BranchId == branch.Id)
            .OrderByDescending(a => a.SubmittedAt).ThenByDescending(a => a.Id)
            .Take(RecentAuditsForRecurring)
            .Select(a => new { a.Id, a.IsGroup, a.TotalScore, a.VisitDate })
            .ToListAsync(ct);
        var auditIdsByResult = await ScoredResults.AuditIdsAsync(_context, recentAudits.Select(a => (a.IsGroup, a.Id)), ct);
        List<int> AuditsOf(bool isGroup, int id) => auditIdsByResult.GetValueOrDefault((isGroup, id)) ?? new List<int>();
        var last = recentAudits.ElementAtOrDefault(0);
        var previous = recentAudits.ElementAtOrDefault(1);
        vm.LastScore = last?.TotalScore;
        vm.PreviousScore = previous?.TotalScore;
        vm.LastAuditDate = last?.VisitDate;
        vm.RecentAuditsCount = recentAudits.Count;

        // Rank among active branches by their latest scored audit (same "latest" rule as BranchRowsQuery).
        if (last is not null)
        {
            var latestScores = await BranchRowsQuery.LatestAuditsPerBranch(_context, 1)
                .Select(a => new { a.BranchId, a.TotalScore })
                .ToListAsync(ct);
            vm.RankedBranches = latestScores.Count;
            vm.Rank = 1 + latestScores.Count(s => s.BranchId != branch.Id && s.TotalScore > last.TotalScore);
        }

        // ---- open tickets of the branch (KPI + departments for the contacts card) ----
        var openTickets = await _context.Tickets
            .Where(t => t.BranchId == branch.Id && t.Status != TicketStatus.Closed && t.Status != TicketStatus.Rejected)
            .Select(t => new { t.DueDate, t.Status, t.AssignedToDepartmentId })
            .ToListAsync(ct);
        vm.OpenTicketsCount = openTickets.Count;
        // Ticket.IsOverdue itself, on the two fields it reads.
        vm.OverdueTicketsCount = openTickets.Count(t => new Ticket { DueDate = t.DueDate, Status = t.Status }.IsOverdue);

        if (last is not null)
            vm.Categories = await LoadCategoriesAsync(AuditsOf(last.IsGroup, last.Id),
                previous is null ? new List<int>() : AuditsOf(previous.IsGroup, previous.Id), ct);

        if (recentAudits.Count > 0)
            vm.RecurringItems = await LoadRecurringAsync(branch.Id, recentAudits.Select(a => AuditsOf(a.IsGroup, a.Id)).ToList(), ct);

        // ---- next visit (opt-in company setting) ----
        vm.ShowNextVisit = await _context.CompanySettings.Select(s => s.ShowNextVisitToBranchManager).FirstOrDefaultAsync(ct);
        if (vm.ShowNextVisit)
        {
            vm.NextVisitDate = await _context.Visits.UpcomingForBranch(branch.Id, today)
                .OrderBy(v => v.ScheduledDate)
                .Select(v => (DateOnly?)v.ScheduledDate)
                .FirstOrDefaultAsync(ct);
        }

        // ---- contacts ----
        var ticketsByDepartment = openTickets
            .Where(t => t.AssignedToDepartmentId.HasValue)
            .GroupBy(t => t.AssignedToDepartmentId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());
        vm.Contacts = await LoadContactsAsync(user.Id, ticketsByDepartment, ct);

        return vm;
    }

    /// <summary>
    /// Priority: overdue tickets → reopened tickets → tasks due today → tickets due within 2 days →
    /// other pending tasks. Other tickets (no deadline, not reopened) and visits aren't listed here.
    /// Within a group: soonest due first, then oldest.
    /// </summary>
    private static List<BranchHomeTodoItem> BuildTodo(List<MyWorkItemViewModel> inbox, DateOnly today, IUrlHelper url,
        HashSet<int> actorBranchIds, int? managedDepartmentId)
    {
        int? Priority(MyWorkItemViewModel i)
        {
            if (i.Type == NotificationEntityType.Ticket)
            {
                if (i.IsOverdue) return 0;
                if (i.TicketStatus == TicketStatus.Reopened) return 1;
                if (i.DueDate is { } d && d.DayNumber - today.DayNumber <= SoonDays) return 3;
                return null;
            }
            if (i.Type == NotificationEntityType.Task)
                return i.IsToday ? 2 : 4;
            // 2026-10-02: an exam enters the list only when it's late or due within 2 days.
            if (i.Type == NotificationEntityType.AssessmentAssignment)
            {
                if (i.IsOverdue) return 0;
                if (i.DueDate is { } ad && ad.DayNumber - today.DayNumber <= SoonDays) return 3;
            }
            return null;
        }

        return inbox
            .Select(i => (Item: i, Priority: Priority(i)))
            .Where(x => x.Priority.HasValue)
            .OrderBy(x => x.Priority)
            .ThenBy(x => x.Item.DueDate ?? DateOnly.MaxValue)
            .ThenBy(x => x.Item.CreatedAt)
            .ThenBy(x => x.Item.Id)
            .Select(x => x.Item.Type switch
            {
                NotificationEntityType.Task => TaskRow(x.Item, today, url),
                NotificationEntityType.AssessmentAssignment => AssessmentRow(x.Item, today, url),
                _ => TicketRow(x.Item, today, url, actorBranchIds, managedDepartmentId)
            })
            .ToList();
    }

    private static BranchHomeTodoItem TicketRow(MyWorkItemViewModel i, DateOnly today, IUrlHelper url,
        HashSet<int> actorBranchIds, int? managedDepartmentId)
    {
        var reopened = i.TicketStatus == TicketStatus.Reopened;
        var isBranchActor = i.BranchId is int b && actorBranchIds.Contains(b);
        var canResolve = TicketsController.CanResolveTicket(i.AssignedToDepartmentId, i.TicketStatus?.ToString() ?? string.Empty,
            isBranchActor, managedDepartmentId);

        var row = new BranchHomeTodoItem
        {
            Kind = reopened ? BranchHomeTodoKind.ReopenedTicket : BranchHomeTodoKind.Ticket,
            Id = i.Id,
            Title = i.Title, // «تذكرة #id — النوع» (MyWorkService)
            ReopenReason = reopened ? i.ReopenReason : null,
            IsLate = i.IsOverdue,
            ToneVar = i.IsOverdue || reopened ? "--rgb-danger" : "--rgb-warning",
            Action = canResolve ? BranchHomeTodoAction.Resolve : BranchHomeTodoAction.View,
            Url = EntityLinks.For(url, NotificationEntityType.Ticket, i.Id)
        };
        if (DueText(i.DueDate, today) is { } due) row.Meta.Add(due);
        if (i.Severity is { } s) row.Meta.Add(SeverityText(s));
        if (i.DepartmentName is not null) row.Meta.Add(i.DepartmentName);
        return row;
    }

    private static BranchHomeTodoItem TaskRow(MyWorkItemViewModel i, DateOnly today, IUrlHelper url)
    {
        var row = new BranchHomeTodoItem
        {
            Kind = BranchHomeTodoKind.Task,
            Id = i.Id,
            Title = UiText.T("مهمة: {0}", i.Title),
            IsLate = i.IsOverdue,
            ToneVar = i.IsOverdue ? "--rgb-danger" : i.IsToday ? "--rgb-warning" : "--rgb-info",
            Action = BranchHomeTodoAction.Complete,
            Url = EntityLinks.For(url, NotificationEntityType.Task, i.Id)
        };
        if (i.SenderName is not null) row.Meta.Add(UiText.T("من {0}", i.SenderName));
        if (DueText(i.DueDate, today) is { } due) row.Meta.Add(due);
        return row;
    }

    private static BranchHomeTodoItem AssessmentRow(MyWorkItemViewModel i, DateOnly today, IUrlHelper url)
    {
        var row = new BranchHomeTodoItem
        {
            Kind = BranchHomeTodoKind.Assessment,
            Id = i.Id,
            Title = i.Title, // «امتحان: {name}» (MyWorkService)
            IsLate = i.IsOverdue,
            ToneVar = i.IsOverdue ? "--rgb-danger" : "--rgb-accent",
            Action = i.AssessmentInProgress ? BranchHomeTodoAction.ContinueExam : BranchHomeTodoAction.StartExam,
            Url = url.Action("Exam", "MyAssessments", new { id = i.Id })!
        };
        if (i.Meta is not null) row.Meta.Add(i.Meta);
        if (i.DueDate is { } d)
        {
            var days = d.DayNumber - today.DayNumber;
            row.Meta.Add(days switch
            {
                < 0 => UiText.T("عدّى الميعاد بـ {0} يوم", -days),
                0 => UiText.T("آخر ميعاد النهارده"),
                1 => UiText.T("آخر ميعاد بكرة"),
                2 => UiText.T("آخر ميعاد بعد يومين"),
                _ => UiText.T("آخر ميعاد بعد {0} أيام", days)
            });
        }
        return row;
    }

    private static string? DueText(DateOnly? due, DateOnly today)
    {
        if (due is not { } d) return null;
        var days = d.DayNumber - today.DayNumber;
        return days switch
        {
            < 0 => UiText.T("متأخرة {0} يوم", -days),
            0 => UiText.T("تستحق اليوم"),
            1 => UiText.T("تستحق بكرة"),
            _ => UiText.T("تستحق بعد {0} أيام", days)
        };
    }

    internal static string SeverityText(SeverityLevel s) => s switch
    {
        SeverityLevel.High => UiText.T("خطورة عالية"),
        SeverityLevel.Medium => UiText.T("خطورة متوسطة"),
        _ => UiText.T("خطورة منخفضة")
    };

    /// <summary>
    /// AuditCategoryScore of the last scored audit vs the previous one: matched by category id,
    /// else by (Arabic) name when the category was replaced (e.g. a copy/move between templates).
    /// </summary>
    /// <remarks>2026-10-09: the audits behind each result (a «زيارة مجمّعة» = its scored parts).</remarks>
    private async Task<List<BranchCategoryScoreRow>> LoadCategoriesAsync(List<int> lastAuditIds, List<int> previousAuditIds, CancellationToken ct)
    {
        var ids = lastAuditIds.Concat(previousAuditIds).ToList();
        var scores = await _context.AuditCategoryScores
            .Where(s => ids.Contains(s.AuditId))
            .Select(s => new { s.AuditId, s.CategoryId, s.Category.Name, s.Category.NameEn, s.Score })
            .ToListAsync(ct);

        var previous = scores.Where(s => previousAuditIds.Contains(s.AuditId)).ToList();
        return scores
            .Where(s => lastAuditIds.Contains(s.AuditId))
            .Select(s =>
            {
                var before = previous.FirstOrDefault(x => x.CategoryId == s.CategoryId)
                             ?? previous.FirstOrDefault(x => x.Name == s.Name);
                return new BranchCategoryScoreRow
                {
                    Name = UiLanguage.Pick(s.Name, s.NameEn),
                    Score = s.Score,
                    Delta = before is null ? null : Math.Round(s.Score - before.Score, 1)
                };
            })
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Name)
            .ToList();
    }

    /// <summary>Questions answered negatively in ≥ 2 of the last (≤ 5) scored audits, top 5 by count.</summary>
    /// <remarks>2026-10-09: one entry (= one dot) per recent scored result, holding the audits behind it.</remarks>
    private async Task<List<BranchRecurringItemRow>> LoadRecurringAsync(int branchId, List<List<int>> recentResults, CancellationToken ct)
    {
        var recentAuditIds = recentResults.SelectMany(ids => ids).ToList();
        var failed = await _context.AuditAnswers
            .Where(a => recentAuditIds.Contains(a.AuditId) && !a.IsChecked)
            .Select(a => new { a.AuditId, a.QuestionId })
            .ToListAsync(ct);

        var top = failed
            .GroupBy(a => a.QuestionId)
            .Select(g => new
            {
                QuestionId = g.Key,
                Dots = recentResults.Select(ids => g.Any(a => ids.Contains(a.AuditId))).ToList()
            })
            .Select(x => new { x.QuestionId, x.Dots, Count = x.Dots.Count(d => d) })
            .Where(x => x.Count >= MinFailuresForRecurring)
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Dots.IndexOf(true)) // failed most recently first
            .ThenBy(x => x.QuestionId)
            .Take(MaxRecurringItems)
            .ToList();
        if (top.Count == 0)
            return new List<BranchRecurringItemRow>();

        // Negative answers so far at this branch, ANY audit — exactly what SubmitAuditCommandHandler
        // counts for OccurrenceCount — so the hint matches the severity the next ticket would get.
        var questionIds = top.Select(x => x.QuestionId).ToList();
        var questions = await _context.AuditQuestions
            .Where(q => questionIds.Contains(q.Id))
            .Select(q => new
            {
                q.Id,
                q.Text,
                q.TextEn,
                q.DefaultSeverity,
                q.IsTicketTrigger,
                NegativeSoFar = q.Answers.Count(a => !a.IsChecked && a.Audit.BranchId == branchId)
            })
            .ToDictionaryAsync(q => q.Id, ct);

        return top
            .Where(x => questions.ContainsKey(x.QuestionId))
            .Select(x =>
            {
                var q = questions[x.QuestionId];
                return new BranchRecurringItemRow
                {
                    QuestionId = q.Id,
                    Reference = AuditQuestion.FormatReference(q.Id),
                    Text = UiLanguage.Pick(q.Text, q.TextEn),
                    FailedCount = x.Count,
                    Dots = x.Dots,
                    NextSeverity = q.IsTicketTrigger ? TicketSeverityRules.NextEscalation(q.NegativeSoFar, q.DefaultSeverity) : null
                };
            })
            .ToList();
    }

    /// <summary>Active QualityManagers, then the manager of each department handling one of this
    /// branch's open tickets (a department with no active manager is listed without buttons).</summary>
    private async Task<List<BranchContactRow>> LoadContactsAsync(string selfId, Dictionary<int, int> ticketsByDepartment, CancellationToken ct)
    {
        var contacts = new List<BranchContactRow>();

        // 2026-10-09 (positions plan, phase 2): the quality contacts = holders of ViewQualityDashboard (was the role).
        var qualityManagers = (await _permissions.UsersHoldingAsync(Policies.ViewQualityDashboard, ct))
            .Where(u => u.IsActive && u.Id != selfId)
            .OrderBy(u => u.FullName);
        contacts.AddRange(qualityManagers.Select(u => new BranchContactRow
        {
            Name = u.FullName,
            Subtitle = UiText.T("مدير جودة"),
            Tel = PhoneLinks.Tel(u.PhoneNumber),
            WhatsApp = PhoneLinks.WhatsApp(u.PhoneNumber),
            ToneVar = "--rgb-accent"
        }));

        if (ticketsByDepartment.Count == 0)
            return contacts;

        var departmentIds = ticketsByDepartment.Keys.ToList();
        var departments = await _context.Departments
            .Where(d => departmentIds.Contains(d.Id))
            .Select(d => new { d.Id, d.Name, d.NameEn })
            .ToListAsync(ct);
        var managers = await _userManager.Users
            .Where(u => u.IsActive && u.ManagedDepartmentId != null && departmentIds.Contains(u.ManagedDepartmentId.Value))
            .Select(u => new { u.Id, u.FullName, u.PhoneNumber, DepartmentId = u.ManagedDepartmentId!.Value })
            .ToListAsync(ct);

        foreach (var d in departments.OrderByDescending(d => ticketsByDepartment[d.Id]).ThenBy(d => d.Name))
        {
            var count = ticketsByDepartment[d.Id];
            var load = count == 1 ? UiText.T("مسؤول عن تذكرة مفتوحة") : UiText.T("مسؤول عن {0} تذاكر مفتوحة", count);
            var name = UiLanguage.Pick(d.Name, d.NameEn);
            var manager = managers.FirstOrDefault(m => m.DepartmentId == d.Id);
            contacts.Add(new BranchContactRow
            {
                Name = manager?.FullName ?? name,
                Subtitle = manager is null ? $"{UiText.T("لا يوجد مدير")} · {load}" : $"{name} · {load}",
                Tel = PhoneLinks.Tel(manager?.PhoneNumber),
                WhatsApp = PhoneLinks.WhatsApp(manager?.PhoneNumber),
                ToneVar = "--rgb-info"
            });
        }

        return contacts;
    }
}
