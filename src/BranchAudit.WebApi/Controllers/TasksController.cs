using System.Security.Claims;
using BranchAudit.WebApi.Localization;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Common;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// "مهامي" + department tasks (2026-09-26).
///   - Index: the unified inbox (pending tasks + active Handler tickets + upcoming visits) for any
///     signed-in user — see MyWorkService. It only ever shows the caller's own items.
///   - Create: department managers only (ApplicationUser.ManagedDepartmentId != null). Target
///     (WorkTaskTarget, 2026-09-26): one person or the whole team — active members of the
///     department they manage only (assignee.DepartmentId == manager.ManagedDepartmentId) — or one
///     branch / all branches, which go to each branch's manager (any department manager may do
///     this). Recipients are resolved here on every request — the form fields are just a
///     convenience. A multi-recipient task is one WorkTask copy per person (shared BatchId).
///     Not a role-based policy on purpose: managing a department is a per-user field, not a role.
///   - Details: the assignee or the manager who created it. Complete: the assignee only.
///   - Comment (2026-09-26): one shared conversation per task submission (BatchId) — the creator
///     and every recipient read and write the same thread; each new comment notifies all the
///     other participants. Completing a copy adds a system line ("نفذ المهمة"). Real-time
///     (2026-09-27): new comments/system lines are pushed to everyone viewing the task via
///     SignalR (Hubs/TaskCommentsHub); conversation logic lives in ITaskConversationService.
/// </summary>
[Authorize]
public class TasksController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly INotificationService _notifications;
    private readonly IMyWorkService _myWork;
    private readonly ITaskConversationService _conversations;

    public TasksController(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        INotificationService notifications, IMyWorkService myWork, ITaskConversationService conversations)
    {
        _conversations = conversations;
        _context = context;
        _userManager = userManager;
        _notifications = notifications;
        _myWork = myWork;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
            return Challenge();

        var items = await _myWork.GetItemsAsync(user);
        foreach (var item in items)
            item.Url = EntityLinks.For(Url, item.Type, item.Id);

        return View(new MyWorkViewModel
        {
            Items = items,
            CanCreateTasks = user.ManagedDepartmentId.HasValue,
            ShowSentTab = user.ManagedDepartmentId.HasValue || await _context.WorkTasks.AnyAsync(t => t.CreatedByUserId == user.Id)
        });
    }

    /// <summary>
    /// "المهام المرسلة" (2026-09-26): every task the caller created, one row per submission (copies
    /// grouped by BatchId; older tasks without one stand alone), newest first, with how many
    /// recipients have done it. Scoped to CreatedByUserId == caller — nobody else's tasks.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Sent()
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
            return Challenge();

        var rows = await SentTasksQuery.BuildAsync(_context, _userManager, user.Id);

        return View(new SentTasksViewModel { Rows = rows, CanCreateTasks = user.ManagedDepartmentId.HasValue });
    }

    // 2026-10-02: optional ?target=&branchId= preselect the form («مهمة لعدة فروع» on
    // Dashboard/BranchesOverview opens it with AllBranches).
    [HttpGet]
    public async Task<IActionResult> Create(WorkTaskTarget? target, int? branchId)
    {
        var manager = await GetCurrentUserAsync();
        if (manager?.ManagedDepartmentId is null)
            return Forbid();

        var vm = await BuildCreateViewModelAsync(manager.ManagedDepartmentId.Value, manager.Id);
        if (target is { } t && Enum.IsDefined(t))
            vm.Target = t;
        vm.BranchId = branchId;
        return View(vm);
    }

    // 2026-10-02: returnUrl (local URLs only) — the «مهمة جديدة» modal on Dashboard/BranchesOverview
    // posts here and goes back to that page: success → the usual toast; validation errors → an error
    // toast there (the full form isn't on that page). Without returnUrl nothing changed.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string? title, string? description, WorkTaskTarget target,
        string? assigneeId, int? branchId, DateOnly? dueDate, string? returnUrl)
    {
        var backTo = Url.IsLocalUrl(returnUrl) ? returnUrl : null;

        var manager = await GetCurrentUserAsync();
        if (manager?.ManagedDepartmentId is null)
            return Forbid();

        var departmentId = manager.ManagedDepartmentId.Value;
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(title))
            errors.Add(UiText.T("لازم تكتب عنوان المهمة."));
        else if (title.Trim().Length > 200)
            errors.Add(UiText.T("عنوان المهمة طويل جدًا (الحد الأقصى 200 حرف)."));

        if (description?.Trim().Length > 2000)
            errors.Add(UiText.T("الوصف طويل جدًا (الحد الأقصى 2000 حرف)."));

        // Recipients are always resolved here from the database — never trusted from the form.
        //   Person / Team: the manager's own department only (same-department rule).
        //   AllBranches / Branch: the manager of each branch — any department manager may do this
        //   (decided 2026-09-26), even though branch managers belong to another department.
        var recipients = new List<(ApplicationUser User, Branch? Branch)>();
        var skippedBranches = 0;
        // A value MVC can't bind (e.g. a forged "9") silently becomes the default (Person) — treat it
        // as "no target chosen" instead of guessing.
        var targetBound = (ModelState[nameof(target)]?.Errors.Count ?? 0) == 0 && Enum.IsDefined(target);
        switch (targetBound ? target : (WorkTaskTarget)(-1))
        {
            case WorkTaskTarget.Person:
                if (string.IsNullOrWhiteSpace(assigneeId))
                    errors.Add(UiText.T("لازم تختار الموظف المسؤول عن المهمة."));
                else
                {
                    var assignee = await _userManager.Users.FirstOrDefaultAsync(
                        u => u.Id == assigneeId && u.IsActive && u.DepartmentId == departmentId);
                    if (assignee is null)
                        errors.Add(UiText.T("الموظف المحدد غير موجود في قسمك."));
                    else
                        recipients.Add((assignee, null));
                }
                break;

            case WorkTaskTarget.Team:
                var members = await TeamMembersQuery(departmentId, manager.Id).ToListAsync();
                if (members.Count == 0)
                    errors.Add(UiText.T("مفيش موظفين نشطين في قسمك تتبعتلهم المهمة."));
                recipients.AddRange(members.Select(m => (m, (Branch?)null)));
                break;

            case WorkTaskTarget.AllBranches:
                var branches = await _context.Branches.Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync();
                var managerByBranch = await GetBranchManagersAsync();
                foreach (var b in branches)
                {
                    if (managerByBranch.TryGetValue(b.Id, out var bm)) recipients.Add((bm, b));
                    else skippedBranches++;
                }
                if (recipients.Count == 0)
                    errors.Add(UiText.T("مفيش ولا فرع نشط له مدير فرع تتبعتله المهمة."));
                break;

            case WorkTaskTarget.Branch:
                var branch = branchId is null ? null
                    : await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId && b.IsActive);
                if (branch is null)
                    errors.Add(UiText.T("لازم تختار فرع صحيح."));
                else if (!(await GetBranchManagersAsync()).TryGetValue(branch.Id, out var branchManager))
                    errors.Add(UiText.T("فرع {0} مالوش مدير فرع حاليًا — مينفعش تتبعتله مهمة.", UiLanguage.Pick(branch.Name, branch.NameEn)));
                else
                    recipients.Add((branchManager, branch));
                break;

            default:
                errors.Add(UiText.T("لازم تختار المهمة لمين."));
                break;
        }

        if (errors.Count > 0)
        {
            if (backTo is not null)
            {
                TempData["ToastError"] = string.Join(" ", errors);
                return LocalRedirect(backTo);
            }

            var vm = await BuildCreateViewModelAsync(departmentId, manager.Id);
            vm.ErrorMessages = errors;
            vm.Title = title;
            vm.Description = description;
            vm.Target = Enum.IsDefined(target) ? target : WorkTaskTarget.Person;
            vm.AssigneeId = assigneeId;
            vm.BranchId = branchId;
            vm.DueDate = dueDate;
            return View(vm);
        }

        // One copy per recipient, all sharing a BatchId — each person completes their own.
        var batchId = Guid.NewGuid();
        var tasks = recipients.Select(r => new WorkTask
        {
            Title = title!.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            AssignedToUserId = r.User.Id,
            CreatedByUserId = manager.Id,
            CreatedBy = manager.Id,
            DueDate = dueDate,
            Status = WorkTaskStatus.Pending,
            Target = target,
            BranchId = r.Branch?.Id,
            BatchId = batchId
        }).ToList();
        _context.WorkTasks.AddRange(tasks);
        await _context.SaveChangesAsync(CancellationToken.None);

        var dueText = dueDate.HasValue
            ? $" — مطلوبة قبل {dueDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}"
            : string.Empty;
        for (var i = 0; i < tasks.Count; i++)
        {
            var branchText = recipients[i].Branch is { } b ? $" (فرع {b.Name})" : string.Empty;
            await _notifications.NotifyAsync(tasks[i].AssignedToUserId,
                $"مهمة جديدة من {manager.FullName}{branchText}: {tasks[i].Title}{dueText}",
                NotificationEntityType.Task, tasks[i].Id);
        }

        TempData["ToastSuccess"] = tasks.Count == 1
            ? UiText.T("تم إسناد المهمة إلى {0}.", recipients[0].User.FullName)
            : (target == WorkTaskTarget.Team ? UiText.T("تم إرسال المهمة إلى {0} موظف.", tasks.Count) : UiText.T("تم إرسال المهمة إلى {0} مدير فرع.", tasks.Count))
              + (skippedBranches > 0 ? " " + UiText.T("({0} فرع مالوش مدير فاتبعتش ليه.)", skippedBranches) : string.Empty);
        return backTo is not null ? LocalRedirect(backTo) : RedirectToAction(nameof(Details), new { id = tasks[0].Id });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var userId = CurrentUserId();
        // Only the assignee or the manager who created it; anyone else gets "not found".
        var task = await _context.WorkTasks.AsNoTracking()
            .Include(t => t.Branch)
            .FirstOrDefaultAsync(t => t.Id == id && (t.AssignedToUserId == userId || t.CreatedByUserId == userId));
        if (task is null)
            return NotFound();

        var assignee = await _userManager.FindByIdAsync(task.AssignedToUserId);
        var creator = await _userManager.FindByIdAsync(task.CreatedByUserId);
        var isDone = task.Status == WorkTaskStatus.Done;

        var vm = new TaskDetailsViewModel
        {
            Id = task.Id,
            Title = task.Title,
            Description = task.Description,
            AssignedToName = assignee?.FullName ?? UiText.T("غير معروف"),
            CreatedByName = creator?.FullName ?? UiText.T("غير معروف"),
            DueDate = task.DueDate,
            CreatedAt = task.CreatedAt,
            CompletedAt = task.CompletedAt,
            IsDone = isDone,
            IsOverdue = !isDone && task.DueDate.HasValue && task.DueDate.Value < AppClock.Today,
            CanComplete = !isDone && task.AssignedToUserId == userId,
            BranchName = task.Branch is null ? null : UiLanguage.Pick(task.Branch.Name, task.Branch.NameEn),
            TargetLabel = SentTasksQuery.TargetLabel(task.Target),
            ViewerIsCreator = task.CreatedByUserId == userId && task.AssignedToUserId != userId
        };

        // The creator of a multi-recipient task sees every copy and who has done it.
        if (task.CreatedByUserId == userId && task.BatchId.HasValue)
        {
            var copies = await _context.WorkTasks.AsNoTracking()
                .Where(t => t.BatchId == task.BatchId && t.CreatedByUserId == userId)
                .Select(t => new { t.Id, t.AssignedToUserId, BranchName = t.Branch != null ? (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name) : null, t.Status, t.CompletedAt })
                .ToListAsync();
            if (copies.Count > 1)
            {
                var ids = copies.Select(c => c.AssignedToUserId).Distinct().ToList();
                var names = await _userManager.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
                vm.BatchRecipients = copies
                    .Select(c => new TaskRecipientRow
                    {
                        TaskId = c.Id,
                        AssigneeName = names.GetValueOrDefault(c.AssignedToUserId, UiText.T("غير معروف")),
                        BranchName = c.BranchName,
                        IsDone = c.Status == WorkTaskStatus.Done,
                        CompletedAt = c.CompletedAt
                    })
                    .OrderBy(r => r.IsDone).ThenBy(r => r.BranchName).ThenBy(r => r.AssigneeName)
                    .ToList();
            }
        }

        // The task's shared conversation — the same thread for the creator and every recipient.
        var batchId = await _conversations.GetConversationForUserAsync(task.Id, userId!);
        if (batchId.HasValue)
        {
            vm.ParticipantCount = (await _conversations.GetParticipantsAsync(batchId.Value)).Count;
            vm.Comments = await _conversations.GetThreadAsync(batchId.Value, userId!);
        }

        return View(vm);
    }

    /// <summary>
    /// The conversation's HTML (the same partial Details renders) — the page reloads it after a
    /// real-time reconnect, so nothing posted while it was offline is missed. Same access rule.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> CommentsThread(int id)
    {
        var userId = CurrentUserId();
        var batchId = userId is null ? null : await _conversations.GetConversationForUserAsync(id, userId);
        if (batchId is null)
            return NotFound();

        return PartialView("_TaskComments", new TaskDetailsViewModel
        {
            Id = id,
            ParticipantCount = (await _conversations.GetParticipantsAsync(batchId.Value)).Count,
            Comments = await _conversations.GetThreadAsync(batchId.Value, userId!)
        });
    }

    /// <summary>
    /// Adds a comment to the task's shared conversation (2026-09-26; real-time 2026-09-27).
    /// <paramref name="id"/> is any copy the caller can open (their own copy, or — for the creator —
    /// any copy of the batch). Every other participant gets a notification (for when they aren't on
    /// the page), and everyone currently viewing the conversation gets it instantly via SignalR.
    /// Sent by the page with fetch (header X-Requested-With: fetch) → JSON; a plain form post
    /// (no JavaScript) still works and redirects back.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Comment(int id, string? body)
    {
        var isFetch = Request.Headers["X-Requested-With"] == "fetch";
        var userId = CurrentUserId();
        var batchId = userId is null ? null : await _conversations.GetConversationForUserAsync(id, userId);
        if (batchId is null)
            return NotFound();

        var text = body?.Trim();
        string? error = string.IsNullOrEmpty(text) ? UiText.T("اكتب التعليق الأول.")
            : text.Length > 2000 ? UiText.T("التعليق طويل جدًا (الحد الأقصى 2000 حرف).") : null;
        if (error is not null)
        {
            if (isFetch) return BadRequest(new { error });
            TempData["ToastError"] = error;
            return Redirect(Url.Action(nameof(Details), new { id }) + "#comments");
        }

        var comment = new TaskComment
        {
            BatchId = batchId.Value,
            AuthorUserId = userId!,
            CreatedBy = userId,
            Body = text!
        };
        _context.TaskComments.Add(comment);
        await _context.SaveChangesAsync(CancellationToken.None);

        await _conversations.BroadcastAsync(comment);

        var task = await _context.WorkTasks.AsNoTracking().FirstAsync(t => t.Id == id);
        var author = await _userManager.FindByIdAsync(userId!);
        var preview = text!.Length > 120 ? text[..119] + "…" : text;
        foreach (var (participantId, participant) in await _conversations.GetParticipantsAsync(batchId.Value))
        {
            if (participantId == userId) continue;
            await _notifications.NotifyAsync(participantId,
                $"تعليق جديد من {author?.FullName ?? "مستخدم"} على مهمة \"{task.Title}\": {preview}",
                NotificationEntityType.Task, participant.TaskId);
        }

        if (isFetch) return Ok(new { id = comment.Id });
        return Redirect(Url.Action(nameof(Details), new { id }) + "#comments");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    // 2026-10-02: optional returnUrl (local URLs only) — «تم التنفيذ» on Dashboard/BranchHome comes
    // back there with the toast. Without it, unchanged (→ مهامي).
    public async Task<IActionResult> Complete(int id, string? returnUrl)
    {
        var backTo = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        var userId = CurrentUserId();
        // Ownership is part of the lookup: only the assignee can complete their own task.
        var task = await _context.WorkTasks.FirstOrDefaultAsync(t => t.Id == id && t.AssignedToUserId == userId);
        if (task is null)
            return NotFound();

        if (task.Status == WorkTaskStatus.Done)
        {
            TempData["ToastError"] = UiText.T("المهمة دي متسجلة إنها اتنفذت بالفعل.");
            return backTo is not null ? LocalRedirect(backTo) : RedirectToAction(nameof(Details), new { id });
        }

        task.Status = WorkTaskStatus.Done;
        task.CompletedAt = DateTime.UtcNow;
        task.UpdatedAt = task.CompletedAt;
        task.UpdatedBy = userId;

        // A system line in the shared conversation, so everyone in it sees who has finished —
        // pushed live to anyone viewing it (no notification for system lines).
        task.BatchId ??= Guid.NewGuid();
        var systemLine = new TaskComment
        {
            BatchId = task.BatchId.Value,
            AuthorUserId = userId!,
            CreatedBy = userId,
            Body = "نفذ المهمة",
            IsSystem = true
        };
        _context.TaskComments.Add(systemLine);
        await _context.SaveChangesAsync(CancellationToken.None);
        await _conversations.BroadcastAsync(systemLine);

        TempData["ToastSuccess"] = UiText.T("تم تسجيل المهمة كمنفذة.");
        return backTo is not null ? LocalRedirect(backTo) : RedirectToAction(nameof(Index));
    }

    private string? CurrentUserId() => User.FindFirstValue(ClaimTypes.NameIdentifier);

    private async Task<ApplicationUser?> GetCurrentUserAsync()
    {
        var userId = CurrentUserId();
        return userId is null ? null : await _userManager.FindByIdAsync(userId);
    }

    /// <summary>Active members of the department, excluding the manager themselves — the recipients
    /// of a "whole team" task.</summary>
    private IQueryable<ApplicationUser> TeamMembersQuery(int departmentId, string managerId) =>
        _userManager.Users.Where(u => u.IsActive && u.DepartmentId == departmentId && u.Id != managerId);

    /// <summary>Active BranchManager-role user per branch (ManagedBranchId) — same lookup as
    /// TicketsController.GetManagerByBranchIdAsync, restricted to active accounts.</summary>
    private async Task<Dictionary<int, ApplicationUser>> GetBranchManagersAsync()
    {
        var branchManagers = await _userManager.GetUsersInRoleAsync(nameof(UserRole.BranchManager));
        return branchManagers
            .Where(u => u.IsActive && u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
    }

    private async Task<TaskCreateViewModel> BuildCreateViewModelAsync(int departmentId, string managerId)
    {
        var department = await _context.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId);
        var assignees = await _userManager.Users
            .Where(u => u.IsActive && u.DepartmentId == departmentId)
            .OrderBy(u => u.FullName)
            .Select(u => new AssigneeOption { Id = u.Id, FullName = u.FullName })
            .ToListAsync();

        var managerByBranch = await GetBranchManagersAsync();
        var branches = (await _context.Branches.AsNoTracking().Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync())
            .Select(b => new BranchTaskOption
            {
                Id = b.Id,
                Name = UiLanguage.Pick(b.Name, b.NameEn),
                ManagerName = managerByBranch.TryGetValue(b.Id, out var m) ? m.FullName : null
            })
            .ToList();

        return new TaskCreateViewModel
        {
            DepartmentName = department?.Name ?? UiText.T("قسمك"),
            Assignees = assignees,
            Branches = branches,
            TeamMemberCount = await TeamMembersQuery(departmentId, managerId).CountAsync()
        };
    }
}
