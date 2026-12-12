using System.Globalization;
using System.Security.Claims;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Filters;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// «المهام» (2026-09-26; Trello board 2026-10-12).
///   - Index: the board (default «مهامي»; other boards = saved filters, see ITaskBoardService) + the «قائمة» view
///     (the unified «مهامي» inbox — tasks + tickets + visits + exams, MyWorkService — loaded from List).
///   - Create (full form): department managers only (ApplicationUser.ManagedDepartmentId != null); who may receive
///     the task = ITaskRecipientResolver (Person/Team = own department, Branch/AllBranches = branch managers).
///     A multi-recipient task is one WorkTask copy per person (shared BatchId).
///   - QuickCreate (board composer): anyone may create a personal task (creator = assignee = me); «عيّن لـ» goes
///     through the same resolver (department managers only).
///   - Details / Card: the copy's assignee or the batch's creator (participants), or read-only a manager above the
///     assignee / the manager of the assignee's department (ITaskBoardService.GetAccessAsync). Everyone else 404.
///   - Who edits what: batch-level fields (title, description, due date, labels, cover, priority, archive, the
///     assignee of a one-copy task) = the CREATOR, applied to every copy; status/order = the copy's ASSIGNEE only
///     (Move, Complete — one code path, ITaskCompletionService); checklist ticks, checklist items, comments and
///     uploads = any participant. Refusals are 403 JSON; ids from the client are never trusted.
///   - Comments (2026-09-26/27): one shared conversation per batch, live over SignalR (Hubs/TaskCommentsHub).
/// Every POST has [ValidateAntiForgeryToken] — fetch calls send the token in the RequestVerificationToken header.
/// 2026-10-21: an unhandled exception in a fetch call → logged + 500 JSON with a reference number (FetchJsonError).
/// </summary>
[Authorize]
[FetchJsonError]
public class TasksController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly INotificationService _notifications;
    private readonly IMyWorkService _myWork;
    private readonly ITaskConversationService _conversations;
    private readonly ITaskBoardService _board;
    private readonly ITaskCompletionService _completion;
    private readonly ITaskRecipientResolver _recipients;
    private readonly ITaskAttachmentService _attachments;
    private readonly IFileStorageService _storage;
    private readonly ITaskColumnService _columns;

    public TasksController(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        INotificationService notifications, IMyWorkService myWork, ITaskConversationService conversations,
        ITaskBoardService board, ITaskCompletionService completion, ITaskRecipientResolver recipients,
        ITaskAttachmentService attachments, IFileStorageService storage, ITaskColumnService columns)
    {
        _columns = columns;
        _context = context;
        _userManager = userManager;
        _notifications = notifications;
        _myWork = myWork;
        _conversations = conversations;
        _board = board;
        _completion = completion;
        _recipients = recipients;
        _attachments = attachments;
        _storage = storage;
    }

    // ======================= pages =======================

    /// <summary>The board (2026-10-12). <paramref name="board"/> = mine | sent | team | branch-{id}; unknown → mine.</summary>
    [HttpGet]
    public async Task<IActionResult> Index(string? board, bool archived = false)
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
            return Challenge();

        return View(await _board.BuildBoardAsync(user, board, archived));
    }

    /// <summary>The «قائمة» view: the unified «مهامي» inbox (unchanged MyWorkService), as a partial.</summary>
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var user = await GetCurrentUserAsync();
        if (user is null)
            return Challenge();

        var items = await _myWork.GetItemsAsync(user);
        foreach (var item in items)
            item.Url = EntityLinks.For(Url, item.Type, item.Id);

        // 2026-10-13: open tasks grouped by the user's own columns, in board order (the list shows open tasks only,
        // so «منجزة» columns never appear).
        var taskItems = items.Where(i => i.Type == NotificationEntityType.Task).ToList();
        var taskIds = taskItems.Select(i => i.Id).ToList();
        var placed = await _context.WorkTasks.AsNoTracking()
            .Where(t => taskIds.Contains(t.Id) && t.AssignedToUserId == user.Id)
            .Select(t => new { t.Id, t.ColumnId, t.Status })
            .ToListAsync();
        var columns = await _columns.EnsureColumnsAsync(user.Id);
        var columnOf = placed.ToDictionary(t => t.Id, t => ITaskColumnService.Resolve(columns, t.ColumnId, t.Status));
        var groups = columns
            .Select(c => new MyWorkTaskGroup(ITaskColumnService.DisplayName(c), c.Kind,
                taskItems.Where(i => columnOf.TryGetValue(i.Id, out var col) && col == c.Id).ToList()))
            .ToList();
        // A task in the inbox that isn't the user's own copy (shouldn't happen) still shows, under its status.
        var stray = taskItems.Where(i => !columnOf.ContainsKey(i.Id)).ToList();
        if (stray.Count > 0)
            groups.Add(new MyWorkTaskGroup(UiText.T("مهام"), WorkTaskStatus.Pending, stray));

        return PartialView("_MyWorkList", new MyWorkViewModel
        {
            Items = items,
            CanCreateTasks = user.ManagedDepartmentId.HasValue,
            TaskGroups = groups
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
    // 2026-10-12: recipients through ITaskRecipientResolver (shared with QuickCreate); «عاجلة» (priority).
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string? title, string? description, WorkTaskTarget target,
        string? assigneeId, int? branchId, DateOnly? dueDate, string? returnUrl, bool urgent = false, List<string>? assigneeIds = null)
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

        // A value MVC can't bind (e.g. a forged "9") silently becomes the default (Person) — treat it
        // as "no target chosen" instead of guessing.
        var targetBound = (ModelState[nameof(target)]?.Errors.Count ?? 0) == 0 && Enum.IsDefined(target);
        // 2026-10-12: «شخص» = one or several people (assigneeIds; the single assigneeId is still accepted).
        var people = (assigneeIds ?? new List<string>()).Append(assigneeId ?? string.Empty).Where(id => id.Length > 0).Distinct().ToList();
        var resolved = await _recipients.ResolveAsync(manager, targetBound ? target : null, people, branchId);
        errors.AddRange(resolved.Errors);
        var recipients = resolved.Recipients;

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
            vm.AssigneeIds = people;
            vm.BranchId = branchId;
            vm.DueDate = dueDate;
            vm.Urgent = urgent;
            return View(vm);
        }

        // One copy per recipient, all sharing a BatchId — each person completes their own.
        var batchId = Guid.NewGuid();
        var tasks = new List<WorkTask>();
        foreach (var r in recipients)
        {
            tasks.Add(new WorkTask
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
                BatchId = batchId,
                Priority = urgent ? WorkTaskPriority.Urgent : WorkTaskPriority.Normal,
                Position = await _board.BottomPositionAsync(r.User.Id, WorkTaskStatus.Pending)
            });
        }
        _context.WorkTasks.AddRange(tasks);
        await _context.SaveChangesAsync(CancellationToken.None);

        var dueText = dueDate.HasValue
            ? $" — مطلوبة قبل {dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
            : string.Empty;
        for (var i = 0; i < tasks.Count; i++)
        {
            if (tasks[i].AssignedToUserId == manager.Id) continue;
            var branchText = recipients[i].Branch is { } b ? $" (فرع {b.Name})" : string.Empty;
            await _notifications.NotifyAsync(tasks[i].AssignedToUserId,
                $"مهمة جديدة من {manager.FullName}{branchText}: {tasks[i].Title}{dueText}",
                NotificationEntityType.Task, tasks[i].Id);
        }

        TempData["ToastSuccess"] = tasks.Count == 1
            ? UiText.T("تم إسناد المهمة إلى {0}.", recipients[0].User.FullName)
            : (target is WorkTaskTarget.Team or WorkTaskTarget.Person ? UiText.T("تم إرسال المهمة إلى {0} موظف.", tasks.Count) : UiText.T("تم إرسال المهمة إلى {0} مدير فرع.", tasks.Count))
              + (resolved.SkippedBranches > 0 ? " " + UiText.T("({0} فرع مالوش مدير فاتبعتش ليه.)", resolved.SkippedBranches) : string.Empty);
        return backTo is not null ? LocalRedirect(backTo) : RedirectToAction(nameof(Details), new { id = tasks[0].Id });
    }

    /// <summary>The card details as a full page — notification links (Tasks/Details/{id}) keep working. Same partial
    /// as the board's details window (Card).</summary>
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var user = await GetCurrentUserAsync();
        var access = user is null ? null : await _board.GetAccessAsync(id, user);
        if (access is null)
            return NotFound();

        var vm = await _board.BuildDetailsAsync(access, user!);
        vm.IsFullPage = true;
        return View(vm);
    }

    /// <summary>2026-10-12: the details window's content (partial) for the board's modal.</summary>
    [HttpGet]
    public async Task<IActionResult> Card(int id)
    {
        var user = await GetCurrentUserAsync();
        var access = user is null ? null : await _board.GetAccessAsync(id, user);
        if (access is null)
            return NotFound();

        return PartialView("_TaskCard", await _board.BuildDetailsAsync(access, user!));
    }

    /// <summary>2026-10-12: one card tile (partial) — the board swaps it in after a move, quick edit or quick create.</summary>
    [HttpGet]
    public async Task<IActionResult> Tile(int id, string? board)
    {
        var user = await GetCurrentUserAsync();
        var access = user is null ? null : await _board.GetAccessAsync(id, user);
        if (access is null)
            return NotFound();
        var card = await _board.BuildTileAsync(access, user!, board is null or "mine");
        return card is null ? NotFound() : PartialView("_TaskCardTile", card);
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
            BatchId = batchId.Value,
            ParticipantCount = (await _conversations.GetParticipantsAsync(batchId.Value)).Count,
            Comments = await _conversations.GetThreadAsync(batchId.Value, userId!)
        });
    }

    /// <summary>
    /// Adds a comment to the task's shared conversation (2026-09-26; real-time 2026-09-27; images/files 2026-10-12).
    /// <paramref name="id"/> is any copy the caller can open as a participant. Every other participant gets a
    /// notification, and everyone viewing the conversation gets it instantly via SignalR. With fetch
    /// (X-Requested-With: fetch) → JSON; a plain form post still works and redirects back.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(TaskAttachmentService.MaxFiles * TaskAttachmentService.MaxBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = TaskAttachmentService.MaxFiles * TaskAttachmentService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> Comment(int id, string? body, List<IFormFile>? files)
    {
        var isFetch = Request.Headers["X-Requested-With"] == "fetch";
        var userId = CurrentUserId();
        var batchId = userId is null ? null : await _conversations.GetConversationForUserAsync(id, userId);
        if (batchId is null)
            return NotFound();

        files ??= new List<IFormFile>();
        var text = body?.Trim() ?? string.Empty;
        string? error = text.Length == 0 && files.Count == 0 ? UiText.T("اكتب التعليق الأول.")
            : text.Length > 2000 ? UiText.T("التعليق طويل جدًا (الحد الأقصى 2000 حرف).")
            : files.Count > 0 ? await _attachments.ValidateAsync(files)
            : null;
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
            Body = text
        };
        _context.TaskComments.Add(comment);
        await _context.SaveChangesAsync(CancellationToken.None);
        if (files.Count > 0)
        {
            _context.TaskAttachments.AddRange(await _attachments.StoreAsync(files, batchId.Value, comment.Id, userId!, HttpContext.RequestAborted));
            await _context.SaveChangesAsync(CancellationToken.None);
        }

        await _conversations.BroadcastAsync(comment);

        var task = await _context.WorkTasks.AsNoTracking().FirstAsync(t => t.Id == id);
        var author = await _userManager.FindByIdAsync(userId!);
        var preview = text.Length == 0 ? "(مرفق)" : text.Length > 120 ? text[..119] + "…" : text;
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

    /// <summary>«تم التنفيذ» (form post). 2026-10-12: the same code as dragging the card into «تمت»
    /// (ITaskCompletionService) — CompletedAt, system line, live push, creator notification.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    // 2026-10-02: optional returnUrl (local URLs only) — «تم التنفيذ» on Dashboard/BranchHome comes
    // back there with the toast. Without it, unchanged (→ مهامي).
    public async Task<IActionResult> Complete(int id, string? returnUrl)
    {
        var backTo = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        var userId = CurrentUserId();
        // Ownership is part of the lookup: only the assignee can complete their own task.
        var task = await _context.WorkTasks.FirstOrDefaultAsync(t => t.Id == id && t.AssignedToUserId == userId && !t.IsArchived);
        if (task is null)
            return NotFound();

        if (task.Status == WorkTaskStatus.Done)
        {
            TempData["ToastError"] = UiText.T("المهمة دي متسجلة إنها اتنفذت بالفعل.");
            return backTo is not null ? LocalRedirect(backTo) : RedirectToAction(nameof(Details), new { id });
        }

        await _board.PlaceAsync(task, null, WorkTaskStatus.Done, null, null);
        await _completion.ChangeStatusAsync(task, WorkTaskStatus.Done, userId!);

        TempData["ToastSuccess"] = UiText.T("تم تسجيل المهمة كمنفذة.");
        return backTo is not null ? LocalRedirect(backTo) : RedirectToAction(nameof(Index));
    }

    // ======================= board JSON actions (2026-10-12) =======================

    public sealed record MoveRequest(int Id, string? Status, int? BeforeId, int? AfterId, int? ColumnId = null);

    /// <summary>Drag & drop / «نقل»: the assignee moves THEIR copy. Into «تمت» = complete, out of it = reopen.
    /// 2026-10-13: <c>columnId</c> = one of the assignee's own columns (the status = its kind); without it, <c>status</c>
    /// = the assignee's first column of that status.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Move([FromBody] MoveRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(request.Id, user, track: true);
        // Someone else's copy (even of a batch you're on) → 403, like a read-only viewer; a missing id → 404.
        if (access is null) return await _context.WorkTasks.AnyAsync(t => t.Id == request.Id)
            ? Fail(403, UiText.T("الحالة بيغيّرها المستلم بس.")) : Fail(404, UiText.T("المهمة مش موجودة."));
        if (!access.IsAssignee) return Fail(403, UiText.T("الحالة بيغيّرها المستلم بس."));
        if (access.Task.IsArchived) return Fail(400, UiText.T("المهمة مؤرشفة."));

        var (status, columnError) = await TargetStatusAsync(user, request.ColumnId, request.Status ?? string.Empty);
        if (columnError is not null) return Fail(400, columnError);

        var task = access.Task;
        await _board.PlaceAsync(task, request.ColumnId, status, request.BeforeId, request.AfterId);
        if (!await _completion.ChangeStatusAsync(task, status, user.Id))
            await _context.SaveChangesAsync(CancellationToken.None);

        return Ok(new { status = status.ToString(), columnId = task.ColumnId, position = task.Position, counts = await _board.CountsAsync(user.Id) });
    }

    /// <summary>The status a card gets in the caller's column <paramref name="columnId"/> (its kind), else the
    /// <paramref name="status"/> name. A column that isn't the caller's own active column is refused.</summary>
    private async Task<(WorkTaskStatus Status, string? Error)> TargetStatusAsync(ApplicationUser user, int? columnId, string? status)
    {
        if (columnId is int id)
        {
            var column = await _context.TaskColumns.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.UserId == user.Id && c.IsActive);
            return column is null ? (default, UiText.T("عمود غير معروف.")) : (column.Kind, null);
        }
        return Enum.TryParse<WorkTaskStatus>(status, out var s) && Enum.IsDefined(s)
            ? (s, null) : (default, UiText.T("عمود غير معروف."));
    }

    public sealed record QuickCreateRequest(string? Title, string? Status, string? AssigneeId, string? DueDate, List<int>? LabelIds,
        List<string>? AssigneeIds = null, int? ColumnId = null);

    /// <summary>The column composer. Default = a personal task; «عيّن لـ» (department managers) = the same Person rule
    /// as Tasks/Create — one or several people (2026-10-12), one copy each in one batch. The caller's own copy (if they
    /// are among the assignees) goes to the bottom of the column; the response says whether there is one
    /// (<c>id</c> null = the task went only to others and lives on «أرسلتها»).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> QuickCreate([FromBody] QuickCreateRequest? request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        // 2026-10-21: a body that isn't valid JSON for the request binds to null (no [ApiController] auto-400 here) —
        // it used to throw a NullReferenceException → «حصل خطأ».
        if (request is null) return Fail(400, UiText.T("بيانات المهمة وصلت ناقصة أو مش مفهومة. حدّث الصفحة وجرّب تاني."));

        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title)) return Fail(400, UiText.T("لازم تكتب عنوان المهمة."));
        if (title.Length > 200) return Fail(400, UiText.T("عنوان المهمة طويل جدًا (الحد الأقصى 200 حرف)."));
        var (status, columnError) = await TargetStatusAsync(user, request.ColumnId, request.Status ?? nameof(WorkTaskStatus.Pending));
        if (columnError is not null) return Fail(400, columnError);
        if (!TryParseDate(request.DueDate, out var dueDate)) return Fail(400, UiText.T("تاريخ غير صحيح."));

        var ids = (request.AssigneeIds ?? new List<string>()).Append(request.AssigneeId ?? string.Empty)
            .Where(id => id.Length > 0).Distinct().ToList();
        var assignees = new List<ApplicationUser> { user };
        if (ids.Count > 0 && !(ids.Count == 1 && ids[0] == user.Id))
        {
            var resolved = await _recipients.ResolveAsync(user, WorkTaskTarget.Person, ids, null);
            if (resolved.Errors.Count > 0) return Fail(403, string.Join(" ", resolved.Errors));
            assignees = resolved.Recipients.Select(r => r.User).ToList();
            if (status == WorkTaskStatus.Done) return Fail(400, UiText.T("مينفعش تضيف مهمة منفذة لحد تاني."));
        }

        var labelIds = await ValidLabelIdsAsync(user, request.LabelIds);
        var batchId = Guid.NewGuid();
        var tasks = new List<WorkTask>();
        foreach (var a in assignees)
        {
            tasks.Add(new WorkTask
            {
                Title = title,
                AssignedToUserId = a.Id,
                CreatedByUserId = user.Id,
                CreatedBy = user.Id,
                DueDate = dueDate,
                Status = status == WorkTaskStatus.Done ? WorkTaskStatus.Pending : status,
                Target = WorkTaskTarget.Person,
                BatchId = batchId,
                Position = await _board.BottomPositionAsync(a.Id, status),
                // 2026-10-13: the caller's own copy goes to the column the composer was opened in (bottom).
                ColumnId = a.Id == user.Id ? request.ColumnId : null
            });
        }
        _context.WorkTasks.AddRange(tasks);
        _context.WorkTaskLabels.AddRange(labelIds.Select(l => new WorkTaskLabel { BatchId = batchId, TaskLabelId = l, CreatedBy = user.Id }));
        await _context.SaveChangesAsync(CancellationToken.None);

        var mine = tasks.FirstOrDefault(t => t.AssignedToUserId == user.Id);
        // A personal task created straight into «تمت» goes through the one completion path.
        if (status == WorkTaskStatus.Done && mine is not null)
            await _completion.ChangeStatusAsync(mine, WorkTaskStatus.Done, user.Id);

        var dueText = dueDate.HasValue ? $" — مطلوبة قبل {dueDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}" : string.Empty;
        foreach (var t in tasks.Where(t => t.AssignedToUserId != user.Id))
            await _notifications.NotifyAsync(t.AssignedToUserId, $"مهمة جديدة من {user.FullName}: {t.Title}{dueText}",
                NotificationEntityType.Task, t.Id);

        return Ok(new
        {
            id = mine?.Id,
            firstId = tasks[0].Id,
            recipients = tasks.Count,
            status = (mine ?? tasks[0]).Status.ToString(),
            position = mine?.Position,
            counts = await _board.CountsAsync(user.Id)
        });
    }

    public sealed record QuickUpdateRequest(int Id, string? Field, string? Value);

    /// <summary>Quick edit + the details window's pickers. Whitelisted fields; batch-level fields are the creator's and
    /// apply to every copy.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> QuickUpdate([FromBody] QuickUpdateRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(request.Id, user, track: true);
        if (access is null) return Fail(404, UiText.T("المهمة مش موجودة."));
        if (!access.IsCreator) return Fail(403, UiText.T("التعديل ده لمنشئ المهمة بس."));
        if (access.Task.IsArchived) return Fail(400, UiText.T("المهمة مؤرشفة."));

        var value = request.Value?.Trim() ?? string.Empty;
        var copies = await BatchCopiesAsync(access);
        switch (request.Field)
        {
            case "title":
                if (value.Length == 0) return Fail(400, UiText.T("لازم تكتب عنوان المهمة."));
                if (value.Length > 200) return Fail(400, UiText.T("عنوان المهمة طويل جدًا (الحد الأقصى 200 حرف)."));
                copies.ForEach(t => t.Title = value);
                break;
            case "description":
                if (value.Length > 2000) return Fail(400, UiText.T("الوصف طويل جدًا (الحد الأقصى 2000 حرف)."));
                copies.ForEach(t => t.Description = value.Length == 0 ? null : value);
                break;
            case "dueDate":
                if (!TryParseDate(value, out var due)) return Fail(400, UiText.T("تاريخ غير صحيح."));
                copies.ForEach(t => t.DueDate = due);
                break;
            case "priority":
                var urgent = value == nameof(WorkTaskPriority.Urgent);
                copies.ForEach(t => t.Priority = urgent ? WorkTaskPriority.Urgent : WorkTaskPriority.Normal);
                break;
            case "labels":
                var wanted = await ValidLabelIdsAsync(user, value.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => int.TryParse(s, out var n) ? n : 0).Where(n => n > 0).ToList(), access.BatchId);
                var current = await _context.WorkTaskLabels.Where(l => l.BatchId == access.BatchId).ToListAsync();
                _context.WorkTaskLabels.RemoveRange(current.Where(l => !wanted.Contains(l.TaskLabelId)));
                _context.WorkTaskLabels.AddRange(wanted.Where(id => current.All(l => l.TaskLabelId != id))
                    .Select(id => new WorkTaskLabel { BatchId = access.BatchId, TaskLabelId = id, CreatedBy = user.Id }));
                break;
            case "cover":
                int? coverId = null;
                if (value.Length > 0)
                {
                    coverId = int.TryParse(value, out var c) ? c : -1;
                    var ok = await _context.TaskAttachments.AnyAsync(a => a.Id == coverId && a.BatchId == access.BatchId && a.IsActive
                        && a.CommentId == null && a.ContentType.StartsWith("image/") && a.ContentType != "image/heic");
                    if (!ok) return Fail(400, UiText.T("الغلاف لازم يكون صورة من مرفقات المهمة."));
                }
                copies.ForEach(t => t.CoverAttachmentId = coverId);
                break;
            case "assignee":
            case "assignees":
                // 2026-10-12: one or several people (csv). Every person keeps their own copy: people added get a new
                // copy (or their earlier removed copy back), people taken off have their copy archived (never deleted).
                if (access.Task.Target != WorkTaskTarget.Person)
                    return Fail(400, UiText.T("المسؤولين بيتغيروا في مهمة «شخص» بس — مش مهمة فريق أو فروع."));
                var people = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
                if (people.Count == 0) people.Add(user.Id);
                var active = copies.Where(t => !t.IsArchived).Select(t => t.AssignedToUserId).ToHashSet();
                var toAdd = people.Where(id => !active.Contains(id)).ToList();
                if (toAdd.Any(id => id != user.Id))
                {
                    var resolved = await _recipients.ResolveAsync(user, WorkTaskTarget.Person, toAdd, null);
                    if (resolved.Errors.Count > 0) return Fail(403, string.Join(" ", resolved.Errors));
                }
                foreach (var t in copies.Where(t => !t.IsArchived && !people.Contains(t.AssignedToUserId)))
                    t.IsArchived = true;
                var added = new List<WorkTask>();
                var creatorItems = await _context.TaskChecklistItems.AsNoTracking()
                    .Where(i => i.WorkTaskId == access.Task.Id && i.IsActive && i.CreatedByUserId == user.Id)
                    .OrderBy(i => i.Order).ToListAsync();
                foreach (var id in toAdd)
                {
                    var back = copies.FirstOrDefault(t => t.AssignedToUserId == id && t.IsArchived);
                    if (back is not null)
                    {
                        back.IsArchived = false;
                        back.Position = await _board.BottomPositionAsync(id, back.Status);
                        added.Add(back);
                        continue;
                    }
                    var copy = new WorkTask
                    {
                        Title = access.Task.Title,
                        Description = access.Task.Description,
                        DueDate = access.Task.DueDate,
                        Priority = access.Task.Priority,
                        CoverAttachmentId = access.Task.CoverAttachmentId,
                        SourceAuditAnswerId = access.Task.SourceAuditAnswerId,
                        AssignedToUserId = id,
                        CreatedByUserId = access.Task.CreatedByUserId,
                        CreatedBy = user.Id,
                        Status = WorkTaskStatus.Pending,
                        Target = WorkTaskTarget.Person,
                        BatchId = access.BatchId,
                        Position = await _board.BottomPositionAsync(id, WorkTaskStatus.Pending)
                    };
                    // The creator's checklist items exist on every copy (ChecklistAdd) — the new copy gets them unticked.
                    copy.ChecklistItems.AddRange(creatorItems.Select(i => new TaskChecklistItem
                    {
                        Text = i.Text, Order = i.Order, AssignedToUserId = i.AssignedToUserId, CreatedByUserId = i.CreatedByUserId, CreatedBy = user.Id
                    }));
                    _context.WorkTasks.Add(copy);
                    added.Add(copy);
                }
                await SaveUpdatedAsync(copies, user.Id);
                foreach (var t in added.Where(t => t.AssignedToUserId != user.Id))
                    await _notifications.NotifyAsync(t.AssignedToUserId, $"مهمة جديدة من {user.FullName}: {t.Title}",
                        NotificationEntityType.Task, t.Id);
                // The copy this request was about may have been taken off — tell the page which copy to show now.
                var shown = access.Task.IsArchived ? copies.Concat(added).FirstOrDefault(t => !t.IsArchived) : access.Task;
                return Ok(new { ok = true, id = shown?.Id });
            default:
                return Fail(400, UiText.T("الحقل ده مش متاح للتعديل."));
        }
        await SaveUpdatedAsync(copies, user.Id);
        return Ok(new { ok = true });
    }

    public sealed record IdRequest(int Id, bool Restore = false);

    /// <summary>«أرشفة» / «استرجاع» (creator): every copy of the batch. Nothing is hard-deleted.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Archive([FromBody] IdRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(request.Id, user, track: true);
        if (access is null) return Fail(404, UiText.T("المهمة مش موجودة."));
        if (!access.IsCreator) return Fail(403, UiText.T("الأرشفة لمنشئ المهمة بس."));

        var copies = await BatchCopiesAsync(access);
        // Copies of people taken off the task (QuickUpdate "assignees") are archived already and keep their older
        // UpdatedAt — archive touches only the live copies, and restore brings back only the copies archived together
        // last time (the latest UpdatedAt), so a restore never re-adds someone who was removed.
        var touched = request.Restore
            ? copies.Where(t => t.IsArchived && t.UpdatedAt == copies.Where(c => c.IsArchived).Max(c => c.UpdatedAt)).ToList()
            : copies.Where(t => !t.IsArchived).ToList();
        touched.ForEach(t => t.IsArchived = !request.Restore);
        await SaveUpdatedAsync(touched, user.Id);
        return Ok(new { archived = !request.Restore, counts = await _board.CountsAsync(user.Id) });
    }

    /// <summary>«أرشفة كل المنجز» on the «تمت» column — the caller's OWN done copies only.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ArchiveDone()
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var mine = await _context.WorkTasks
            .Where(t => t.AssignedToUserId == user.Id && t.Status == WorkTaskStatus.Done && !t.IsArchived)
            .ToListAsync();
        mine.ForEach(t => t.IsArchived = true);
        await SaveUpdatedAsync(mine, user.Id);
        return Ok(new { archived = mine.Count, counts = await _board.CountsAsync(user.Id) });
    }

    /// <summary>«نسخ»: a new personal task with the same title, description, priority, labels and checklist (unticked).
    /// Attachments are not copied.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Copy([FromBody] IdRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(request.Id, user);
        if (access is null) return Fail(404, UiText.T("المهمة مش موجودة."));
        if (!access.IsParticipant) return Fail(403, UiText.T("مش مسموحلك تنسخ المهمة دي."));

        var source = access.Task;
        var copy = new WorkTask
        {
            Title = source.Title,
            Description = source.Description,
            Priority = source.Priority,
            DueDate = source.DueDate,
            AssignedToUserId = user.Id,
            CreatedByUserId = user.Id,
            CreatedBy = user.Id,
            Status = WorkTaskStatus.Pending,
            Target = WorkTaskTarget.Person,
            BatchId = Guid.NewGuid(),
            Position = await _board.BottomPositionAsync(user.Id, WorkTaskStatus.Pending)
        };
        _context.WorkTasks.Add(copy);
        var labelIds = await _context.WorkTaskLabels.Where(l => l.BatchId == access.BatchId).Select(l => l.TaskLabelId).ToListAsync();
        _context.WorkTaskLabels.AddRange(labelIds.Select(l => new WorkTaskLabel { BatchId = copy.BatchId!.Value, TaskLabelId = l, CreatedBy = user.Id }));
        var items = await _context.TaskChecklistItems.AsNoTracking()
            .Where(i => i.WorkTaskId == source.Id && i.IsActive).OrderBy(i => i.Order).ThenBy(i => i.Id).ToListAsync();
        copy.ChecklistItems.AddRange(items.Select((i, n) => new TaskChecklistItem
        {
            Text = i.Text,
            Order = n + 1,
            CreatedByUserId = user.Id,
            CreatedBy = user.Id
        }));
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(new { id = copy.Id, counts = await _board.CountsAsync(user.Id) });
    }

    // ---- checklist (items are per copy) ----

    public sealed record ChecklistRequest(int Id, int ItemId, string? Text, string? AssigneeId);

    /// <summary>Adds an item. The creator adds it to every copy of the batch; a recipient to their own copy only.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChecklistAdd([FromBody] ChecklistRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(request.Id, user);
        if (access is null) return Fail(404, UiText.T("المهمة مش موجودة."));
        if (!access.IsParticipant || access.Task.IsArchived) return Fail(403, UiText.T("مش مسموحلك تعدّل المهمة دي."));
        var text = request.Text?.Trim() ?? string.Empty;
        if (text.Length == 0) return Fail(400, UiText.T("اكتب البند الأول."));
        if (text.Length > 300) return Fail(400, UiText.T("البند طويل جدًا (الحد الأقصى 300 حرف)."));

        string? itemAssignee = null;
        if (!string.IsNullOrEmpty(request.AssigneeId))
        {
            // Only someone already on the task (a copy's assignee or the creator).
            var onTask = await _context.WorkTasks.AnyAsync(t => t.BatchId == access.BatchId
                && (t.AssignedToUserId == request.AssigneeId || t.CreatedByUserId == request.AssigneeId));
            if (!onTask) return Fail(400, UiText.T("الشخص ده مش في المهمة."));
            itemAssignee = request.AssigneeId;
        }

        var taskIds = access.IsCreator && access.BatchId != Guid.Empty
            ? await _context.WorkTasks.Where(t => t.BatchId == access.BatchId).Select(t => t.Id).ToListAsync()
            : new List<int> { access.Task.Id };
        var maxOrders = await _context.TaskChecklistItems.Where(i => taskIds.Contains(i.WorkTaskId))
            .GroupBy(i => i.WorkTaskId).Select(g => new { g.Key, Max = g.Max(i => i.Order) })
            .ToDictionaryAsync(x => x.Key, x => x.Max);
        _context.TaskChecklistItems.AddRange(taskIds.Select(tid => new TaskChecklistItem
        {
            WorkTaskId = tid,
            Text = text,
            AssignedToUserId = itemAssignee,
            Order = maxOrders.GetValueOrDefault(tid) + 1,
            CreatedByUserId = user.Id,
            CreatedBy = user.Id
        }));
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(await ChecklistSummaryAsync(access.Task.Id));
    }

    /// <summary>Ticks / unticks an item of a copy the caller participates in.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChecklistToggle([FromBody] ChecklistRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var item = await _context.TaskChecklistItems.FirstOrDefaultAsync(i => i.Id == request.ItemId && i.IsActive);
        var access = item is null ? null : await _board.GetAccessAsync(item.WorkTaskId, user);
        if (access is null) return Fail(404, UiText.T("البند مش موجود."));
        if (!access.IsParticipant || access.Task.IsArchived) return Fail(403, UiText.T("مش مسموحلك تعدّل المهمة دي."));

        item!.IsDone = !item.IsDone;
        item.DoneAt = item.IsDone ? DateTime.UtcNow : null;
        item.DoneByUserId = item.IsDone ? user.Id : null;
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedBy = user.Id;
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(await ChecklistSummaryAsync(item.WorkTaskId));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChecklistRename([FromBody] ChecklistRequest request) => await EditChecklistItemAsync(request, remove: false);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChecklistRemove([FromBody] ChecklistRequest request) => await EditChecklistItemAsync(request, remove: true);

    /// <summary>The section's «حذف»: the creator removes every item of the batch; a recipient their own items.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChecklistClear([FromBody] ChecklistRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(request.Id, user);
        if (access is null) return Fail(404, UiText.T("المهمة مش موجودة."));
        if (!access.IsParticipant || access.Task.IsArchived) return Fail(403, UiText.T("مش مسموحلك تعدّل المهمة دي."));

        var items = access.IsCreator && access.BatchId != Guid.Empty
            ? await _context.TaskChecklistItems.Where(i => i.IsActive && i.WorkTask.BatchId == access.BatchId).ToListAsync()
            : await _context.TaskChecklistItems.Where(i => i.IsActive && i.WorkTaskId == access.Task.Id && i.CreatedByUserId == user.Id).ToListAsync();
        items.ForEach(i => { i.IsActive = false; i.UpdatedAt = DateTime.UtcNow; i.UpdatedBy = user.Id; });
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(await ChecklistSummaryAsync(access.Task.Id));
    }

    // ---- attachments (batch-level, private storage) ----

    /// <summary>Uploads card attachments (any participant). Validation: ITaskAttachmentService.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(TaskAttachmentService.MaxFiles * TaskAttachmentService.MaxBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = TaskAttachmentService.MaxFiles * TaskAttachmentService.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> AttachmentUpload(int id, List<IFormFile>? files)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(id, user);
        if (access is null) return Fail(404, UiText.T("المهمة مش موجودة."));
        if (!access.IsParticipant || access.Task.IsArchived || access.BatchId == Guid.Empty)
            return Fail(403, UiText.T("مش مسموحلك تضيف مرفقات للمهمة دي."));

        files ??= new List<IFormFile>();
        var error = await _attachments.ValidateAsync(files);
        if (error is not null) return Fail(400, error);

        var rows = await _attachments.StoreAsync(files, access.BatchId, null, user.Id, HttpContext.RequestAborted);
        _context.TaskAttachments.AddRange(rows);
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(new { ids = rows.Select(r => r.Id) });
    }

    public sealed record AttachmentRequest(int AttachmentId);

    /// <summary>Soft-removes a card attachment: the batch's creator, or whoever uploaded it.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachmentRemove([FromBody] AttachmentRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var (file, isCreator, isParticipant) = await AttachmentAccessAsync(request.AttachmentId, user.Id);
        if (file is null || !isParticipant) return Fail(404, UiText.T("المرفق مش موجود."));
        if (file.CommentId != null || !(isCreator || file.UploadedByUserId == user.Id))
            return Fail(403, UiText.T("مش مسموحلك تشيل المرفق ده."));

        file.IsActive = false;
        file.UpdatedAt = DateTime.UtcNow;
        file.UpdatedBy = user.Id;
        await _context.WorkTasks.Where(t => t.BatchId == file.BatchId && t.CoverAttachmentId == file.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.CoverAttachmentId, (int?)null));
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(new { ok = true });
    }

    /// <summary>«غلاف»: the creator picks a card image as the cover of every copy.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AttachmentSetCover([FromBody] AttachmentRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var (file, isCreator, isParticipant) = await AttachmentAccessAsync(request.AttachmentId, user.Id);
        if (file is null || !isParticipant) return Fail(404, UiText.T("المرفق مش موجود."));
        if (!isCreator) return Fail(403, UiText.T("التعديل ده لمنشئ المهمة بس."));
        if (file.CommentId != null || !file.IsImage || file.ContentType == "image/heic")
            return Fail(400, UiText.T("الغلاف لازم يكون صورة من مرفقات المهمة."));

        await _context.WorkTasks.Where(t => t.BatchId == file.BatchId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.CoverAttachmentId, (int?)file.Id));
        return Ok(new { ok = true });
    }

    /// <summary>Serves an attachment after re-checking access to its batch (no public path). Images inline (lightbox),
    /// everything else as a download. Outsiders: 404.</summary>
    [HttpGet]
    public async Task<IActionResult> AttachmentDownload(int id)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Challenge();
        var file = await _context.TaskAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id && a.IsActive);
        if (file is null || !await _board.CanReadBatchAsync(file.BatchId, user))
            return NotFound();
        var path = _storage.GetPrivateFilePath(file.FilePath);
        if (path is null)
            return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return file.IsImage && file.ContentType != "image/heic"
            ? PhysicalFile(path, file.ContentType)
            : PhysicalFile(path, file.ContentType, file.FileName);
    }

    // ---- the caller's own «مهامي» columns (2026-10-13; rules in ITaskColumnService) ----

    public sealed record ColumnRequest(int Id = 0, string? Name = null, string? Kind = null,
        int? BeforeId = null, int? AfterId = null, int? MoveToId = null);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ColumnCreate([FromBody] ColumnRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        if (!Enum.TryParse<WorkTaskStatus>(request.Kind, out var kind) || !Enum.IsDefined(kind))
            return Fail(400, UiText.T("نوع العمود غير معروف."));
        return ColumnResult(await _columns.CreateAsync(user.Id, request.Name, kind));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ColumnRename([FromBody] ColumnRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        return ColumnResult(await _columns.RenameAsync(user.Id, request.Id, request.Name));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ColumnMove([FromBody] ColumnRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        return ColumnResult(await _columns.MoveAsync(user.Id, request.Id, request.BeforeId, request.AfterId));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ColumnDelete([FromBody] ColumnRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        return ColumnResult(await _columns.DeleteAsync(user.Id, request.Id, request.MoveToId));
    }

    private IActionResult ColumnResult(TaskColumnResult result) =>
        result.Status != 200
            ? Fail(result.Status, result.Error ?? UiText.T("حدث خطأ."))
            : Ok(result.Column is null ? new { } : new
            {
                id = result.Column.Id,
                name = ITaskColumnService.DisplayName(result.Column),
                kind = result.Column.Kind.ToString()
            });

    // ---- labels + pickers ----

    [HttpGet]
    public async Task<IActionResult> LabelsList()
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        return Ok(await _board.AvailableLabelsAsync(user));
    }

    public sealed record LabelRequest(string? Name, string? ColorKey);

    /// <summary>Creates a label inline (or returns the existing one with that name). Scope: the caller's department.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LabelCreate([FromBody] LabelRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length == 0) return Fail(400, UiText.T("اكتب اسم الوسم."));
        if (name.Length > 40) return Fail(400, UiText.T("اسم الوسم طويل جدًا (الحد الأقصى 40 حرف)."));
        var color = TaskLabelColors.All.Contains(request.ColorKey) ? request.ColorKey! : TaskLabelColors.Navy;

        var existing = (await _board.AvailableLabelsAsync(user)).FirstOrDefault(l => l.Name == name);
        if (existing is not null) return Ok(existing);

        var label = new TaskLabel
        {
            Name = name,
            ColorKey = color,
            DepartmentId = user.ManagedDepartmentId ?? user.DepartmentId,
            CreatedByUserId = user.Id,
            CreatedBy = user.Id
        };
        _context.TaskLabels.Add(label);
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(new TaskLabelOption { Id = label.Id, Name = label.Name, ColorKey = label.ColorKey });
    }

    /// <summary>People for «عيّن لـ» / «تغيير المسؤول»: yourself, plus your department for department managers.</summary>
    [HttpGet]
    public async Task<IActionResult> Assignees()
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        return Ok(await _recipients.AssignableAsync(user));
    }

    /// <summary>What the quick-edit stack and its pickers need about one card (and what the viewer may do).</summary>
    [HttpGet]
    public async Task<IActionResult> CardData(int id)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var access = await _board.GetAccessAsync(id, user);
        if (access is null) return Fail(404, UiText.T("المهمة مش موجودة."));

        var task = access.Task;
        var copies = await _context.WorkTasks.CountAsync(t => t.BatchId == access.BatchId);
        var images = await _context.TaskAttachments.AsNoTracking()
            .Where(a => a.BatchId == access.BatchId && a.IsActive && a.CommentId == null && a.ContentType.StartsWith("image/") && a.ContentType != "image/heic")
            .OrderBy(a => a.Id).Select(a => new { id = a.Id, fileName = a.FileName }).ToListAsync();
        return Ok(new
        {
            id = task.Id,
            title = task.Title,
            status = task.Status.ToString(),
            dueDate = task.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            priority = task.Priority.ToString(),
            assigneeId = task.AssignedToUserId,
            assigneeIds = await _context.WorkTasks.Where(t => t.BatchId == access.BatchId && t.IsArchived == task.IsArchived).Select(t => t.AssignedToUserId).Distinct().ToListAsync(),
            labelIds = await _context.WorkTaskLabels.Where(l => l.BatchId == access.BatchId).Select(l => l.TaskLabelId).ToListAsync(),
            coverId = task.CoverAttachmentId,
            images,
            isArchived = task.IsArchived,
            canEdit = access.IsCreator && !task.IsArchived,
            canRestore = access.IsCreator && task.IsArchived,
            canMove = access.IsAssignee && !task.IsArchived,
            canCopy = access.IsParticipant,
            canChangeAssignee = access.IsCreator && !task.IsArchived && task.Target == WorkTaskTarget.Person && user.ManagedDepartmentId.HasValue
        });
    }

    // ======================= helpers =======================

    private ObjectResult Fail(int status, string error) => StatusCode(status, new { error });

    private string? CurrentUserId() => User.FindFirstValue(ClaimTypes.NameIdentifier);

    private async Task<ApplicationUser?> GetCurrentUserAsync()
    {
        var userId = CurrentUserId();
        return userId is null ? null : await _userManager.FindByIdAsync(userId);
    }

    private static bool TryParseDate(string? value, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(value))
            return true;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return false;
        date = d;
        return true;
    }

    /// <summary>Every copy of the batch, tracked (the access's own copy included).</summary>
    private async Task<List<WorkTask>> BatchCopiesAsync(TaskAccess access) =>
        access.BatchId == Guid.Empty
            ? new List<WorkTask> { access.Task }
            : await _context.WorkTasks.Where(t => t.BatchId == access.BatchId).ToListAsync();

    private async Task SaveUpdatedAsync(List<WorkTask> tasks, string userId)
    {
        var now = DateTime.UtcNow;
        tasks.ForEach(t => { t.UpdatedAt = now; t.UpdatedBy = userId; });
        await _context.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>Label ids the user may use (their available labels, plus ones already on <paramref name="batchId"/>).</summary>
    private async Task<List<int>> ValidLabelIdsAsync(ApplicationUser user, List<int>? ids, Guid? batchId = null)
    {
        if (ids is null || ids.Count == 0)
            return new List<int>();
        var allowed = (await _board.AvailableLabelsAsync(user)).Select(l => l.Id).ToHashSet();
        if (batchId is Guid b)
            allowed.UnionWith(await _context.WorkTaskLabels.Where(l => l.BatchId == b).Select(l => l.TaskLabelId).ToListAsync());
        return ids.Distinct().Where(allowed.Contains).Take(10).ToList();
    }

    private async Task<object> ChecklistSummaryAsync(int taskId)
    {
        var items = await _context.TaskChecklistItems.Where(i => i.WorkTaskId == taskId && i.IsActive)
            .Select(i => i.IsDone).ToListAsync();
        return new { total = items.Count, done = items.Count(d => d) };
    }

    /// <summary>Rename / remove one item: the batch's creator, or whoever added the item. The creator's own items
    /// exist on every copy (ChecklistAdd), so the change applies to the matching item on each copy.</summary>
    private async Task<IActionResult> EditChecklistItemAsync(ChecklistRequest request, bool remove)
    {
        var user = await GetCurrentUserAsync();
        if (user is null) return Unauthorized();
        var item = await _context.TaskChecklistItems.FirstOrDefaultAsync(i => i.Id == request.ItemId && i.IsActive);
        var access = item is null ? null : await _board.GetAccessAsync(item.WorkTaskId, user);
        if (access is null) return Fail(404, UiText.T("البند مش موجود."));
        if (!access.IsParticipant || access.Task.IsArchived || !(access.IsCreator || item!.CreatedByUserId == user.Id))
            return Fail(403, UiText.T("مش مسموحلك تعدّل البند ده."));
        var text = request.Text?.Trim() ?? string.Empty;
        if (!remove && text.Length == 0) return Fail(400, UiText.T("اكتب البند الأول."));
        if (text.Length > 300) return Fail(400, UiText.T("البند طويل جدًا (الحد الأقصى 300 حرف)."));

        var targets = new List<TaskChecklistItem> { item! };
        if (item!.CreatedByUserId == access.Task.CreatedByUserId && access.BatchId != Guid.Empty)
            targets = await _context.TaskChecklistItems
                .Where(i => i.IsActive && i.WorkTask.BatchId == access.BatchId && i.CreatedByUserId == item.CreatedByUserId
                            && i.Text == item.Text && i.Order == item.Order)
                .ToListAsync();
        foreach (var t in targets)
        {
            if (remove) t.IsActive = false; else t.Text = text;
            t.UpdatedAt = DateTime.UtcNow;
            t.UpdatedBy = user.Id;
        }
        await _context.SaveChangesAsync(CancellationToken.None);
        return Ok(await ChecklistSummaryAsync(item.WorkTaskId));
    }

    /// <summary>An attachment and the caller's relation to its batch (creator of a copy / participant of any copy).</summary>
    private async Task<(TaskAttachment? File, bool IsCreator, bool IsParticipant)> AttachmentAccessAsync(int attachmentId, string userId)
    {
        var file = await _context.TaskAttachments.FirstOrDefaultAsync(a => a.Id == attachmentId && a.IsActive);
        if (file is null)
            return (null, false, false);
        var rel = await _context.WorkTasks.Where(t => t.BatchId == file.BatchId && !t.IsArchived)
            .Select(t => new { Creator = t.CreatedByUserId == userId, Assignee = t.AssignedToUserId == userId })
            .ToListAsync();
        var isCreator = rel.Any(r => r.Creator);
        return (file, isCreator, isCreator || rel.Any(r => r.Assignee));
    }

    private async Task<TaskCreateViewModel> BuildCreateViewModelAsync(int departmentId, string managerId)
    {
        var department = await _context.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId);
        var assignees = await _userManager.Users
            .Where(u => u.IsActive && u.DepartmentId == departmentId)
            .OrderBy(u => u.FullName)
            .Select(u => new AssigneeOption { Id = u.Id, FullName = u.FullName })
            .ToListAsync();

        var managerByBranch = await _recipients.BranchManagersAsync();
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
            TeamMemberCount = await _recipients.TeamMembersQuery(departmentId, managerId).CountAsync()
        };
    }
}
