using System.Globalization;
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

/// <summary>What one user may do with one task copy (2026-10-12). Built only by <see cref="ITaskBoardService.GetAccessAsync"/>.</summary>
public sealed class TaskAccess
{
    public required WorkTask Task { get; init; }

    /// <summary>The batch / conversation key (Guid.Empty only for a read-only viewer of a pre-batch task).</summary>
    public Guid BatchId { get; init; }

    public bool IsAssignee { get; init; }
    public bool IsCreator { get; init; }

    /// <summary>Creator or the copy's assignee: comment, tick/add checklist items, upload. Everyone else who gets an
    /// access object is a read-only viewer (a manager above the assignee, or the manager of the assignee's department).</summary>
    public bool IsParticipant => IsAssignee || IsCreator;
}

/// <summary>
/// 2026-10-12: Trello board («المهام») — the server side of every board/card action, so TasksController stays thin
/// and every rule lives once:
///   • Access (decision 4): the copy's assignee and the batch's creator are participants; a manager above the
///     assignee (IHierarchyResolver — the 2026-10-10 Details rule) or the manager of the assignee's department
///     («كل الفريق») may read. Everyone else: not found.
///   • Boards (phase 1 = saved filters): «مهامي» (my copies, draggable) · «أرسلتها» (batches I created for others) ·
///     «كل الفريق» (department managers: members' tasks) · one per branch (my «فروعه» via IOrgScopeService, plus
///     branches of tasks I can already see). Outside «مهامي» a batch is ONE card placed by its aggregate status.
///   • Order inside a column = WorkTask.Position (midpoint of the neighbours; renumbered 1000, 2000… when tight).
///   • 2026-10-13: «مهامي» shows the viewer's own columns (ITaskColumnService — each has a status kind); the other
///     boards keep one column per status.
/// </summary>
public interface ITaskBoardService
{
    Task<TaskAccess?> GetAccessAsync(int taskId, ApplicationUser user, bool track = false);

    /// <summary>May <paramref name="user"/> open anything of this batch (any copy) — attachment downloads.</summary>
    Task<bool> CanReadBatchAsync(Guid batchId, ApplicationUser user);

    Task<TaskBoardViewModel> BuildBoardAsync(ApplicationUser user, string? boardKey, bool archived);

    Task<TaskDetailsViewModel> BuildDetailsAsync(TaskAccess access, ApplicationUser viewer);

    /// <summary>One card as the board shows it (after a move / quick edit / quick create): on «مهامي» the viewer's own
    /// copy, elsewhere the whole batch (aggregate status). The caller has checked access.</summary>
    Task<TaskCardViewModel?> BuildTileAsync(TaskAccess access, ApplicationUser viewer, bool myBoard);

    /// <summary>Sets <paramref name="task"/>.Position (and ColumnId) for a drop into the assignee's column
    /// <paramref name="columnId"/> — null = their first column of <paramref name="status"/> — between the given
    /// neighbours (ids of the assignee's own cards in that column; anything else is ignored). Renumbers the column
    /// when the gap is under 0.001. The caller has checked the column is the assignee's and of that status, and saves.</summary>
    Task PlaceAsync(WorkTask task, int? columnId, WorkTaskStatus status, int? beforeId, int? afterId);

    /// <summary>Position for a card added at the bottom of the assignee's column.</summary>
    Task<double> BottomPositionAsync(string assigneeId, WorkTaskStatus status);

    /// <summary>The assignee's non-archived cards per column + open/overdue — the «مهامي» header after a move.</summary>
    Task<object> CountsAsync(string userId);

    Task<List<TaskLabelOption>> AvailableLabelsAsync(ApplicationUser user);

    static string Initials(string? name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "؟",
            1 => parts[0][..Math.Min(2, parts[0].Length)],
            _ => $"{parts[0][0]}{parts[1][0]}"
        };
    }

    static string ColumnName(WorkTaskStatus status) => status switch
    {
        WorkTaskStatus.InProgress => UiText.T("قيد التنفيذ"),
        WorkTaskStatus.Done => UiText.T("تمت"),
        _ => UiText.T("جديدة")
    };

    static readonly WorkTaskStatus[] ColumnOrder = { WorkTaskStatus.Pending, WorkTaskStatus.InProgress, WorkTaskStatus.Done };
}

public class TaskBoardService : ITaskBoardService
{
    private const double Gap = 1000d;
    private const double MinGap = 0.001d;

    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ITaskConversationService _conversations;
    private readonly IHierarchyResolver _hierarchy;
    private readonly IOrgScopeService _scope;
    private readonly IMyWorkService _myWork;
    private readonly ITaskRecipientResolver _recipients;
    private readonly ITaskColumnService _columns;

    public TaskBoardService(IApplicationDbContext context, UserManager<ApplicationUser> userManager,
        ITaskConversationService conversations, IHierarchyResolver hierarchy, IOrgScopeService scope,
        IMyWorkService myWork, ITaskRecipientResolver recipients, ITaskColumnService columns)
    {
        _columns = columns;
        _context = context;
        _userManager = userManager;
        _conversations = conversations;
        _hierarchy = hierarchy;
        _scope = scope;
        _myWork = myWork;
        _recipients = recipients;
    }

    // ---------------- access ----------------

    public async Task<TaskAccess?> GetAccessAsync(int taskId, ApplicationUser user, bool track = false)
    {
        var query = track ? _context.WorkTasks : _context.WorkTasks.AsNoTracking();
        var task = await query.Include(t => t.Branch).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task is null)
            return null;

        var isAssignee = task.AssignedToUserId == user.Id;
        var isCreator = task.CreatedByUserId == user.Id;
        if (!isAssignee && !isCreator && !await IsReadOnlyViewerAsync(task.AssignedToUserId, task.BranchId, user))
            return null;

        var batchId = task.BatchId;
        if (batchId is null && (isAssignee || isCreator))
        {
            // Same BatchId safety net the conversation uses (pre-AddTaskComments rows).
            batchId = await _conversations.GetConversationForUserAsync(task.Id, user.Id);
            if (track && batchId.HasValue)
                _context.WorkTasks.Entry(task).Property(t => t.BatchId).CurrentValue = batchId;
        }
        return new TaskAccess { Task = task, BatchId = batchId ?? Guid.Empty, IsAssignee = isAssignee, IsCreator = isCreator };
    }

    public async Task<bool> CanReadBatchAsync(Guid batchId, ApplicationUser user)
    {
        var copies = await _context.WorkTasks.AsNoTracking()
            .Where(t => t.BatchId == batchId)
            .OrderBy(t => t.Id)
            .Select(t => new { t.AssignedToUserId, t.CreatedByUserId, t.BranchId })
            .ToListAsync();
        if (copies.Any(c => c.AssignedToUserId == user.Id || c.CreatedByUserId == user.Id))
            return true;
        foreach (var c in copies.Take(20))
            if (await IsReadOnlyViewerAsync(c.AssignedToUserId, c.BranchId, user))
                return true;
        return false;
    }

    private async Task<bool> IsReadOnlyViewerAsync(string assigneeId, int? branchId, ApplicationUser user)
    {
        if (user.ManagedDepartmentId is int departmentId
            && await _userManager.Users.AnyAsync(u => u.Id == assigneeId && u.DepartmentId == departmentId))
            return true;
        return (await _hierarchy.ResolveUpwardAsync(new OrgItem(branchId, null, assigneeId), assigneeId, null))
            .Any(s => s.Holders.Any(h => h.Id == user.Id));
    }

    // ---------------- board ----------------

    private sealed record CopyRow(int Id, Guid? BatchId, string Title, string? Description, WorkTaskStatus Status, double Position,
        DateTime CreatedAt, DateOnly? DueDate, DateTime? CompletedAt, string AssignedToUserId, string CreatedByUserId,
        int? BranchId, string? BranchName, WorkTaskTarget Target, WorkTaskPriority Priority, bool FromAudit, int? CoverAttachmentId, bool IsArchived,
        int? ColumnId);

    public async Task<TaskBoardViewModel> BuildBoardAsync(ApplicationUser user, string? boardKey, bool archived)
    {
        var me = user.Id;
        var memberIds = user.ManagedDepartmentId is int dep
            ? await _userManager.Users.Where(u => u.IsActive && u.DepartmentId == dep).Select(u => u.Id).ToListAsync()
            : new List<string>();

        // Boards: fixed ones, then one per branch.
        var boards = new List<TaskBoardOption> { new() { Key = "mine", Name = UiText.T("مهامي"), Icon = "inbox" } };
        if (user.ManagedDepartmentId.HasValue || await _context.WorkTasks.AnyAsync(t => t.CreatedByUserId == me && t.AssignedToUserId != me))
            boards.Add(new() { Key = "sent", Name = UiText.T("أرسلتها"), Icon = "send" });
        if (user.ManagedDepartmentId.HasValue)
            boards.Add(new() { Key = "team", Name = UiText.T("كل الفريق"), Icon = "users" });

        var branchIds = await _scope.ResponsibleBranchIdsAsync(me);
        branchIds.UnionWith(await _context.WorkTasks
            .Where(t => t.BranchId != null && (t.AssignedToUserId == me || t.CreatedByUserId == me))
            .Select(t => t.BranchId!.Value).Distinct().ToListAsync());
        var branches = await _context.Branches.AsNoTracking()
            .Where(b => b.IsActive && branchIds.Contains(b.Id))
            .OrderBy(b => b.Name)
            .Select(b => new { b.Id, b.Name, b.NameEn })
            .ToListAsync();
        boards.AddRange(branches.Select(b => new TaskBoardOption
        {
            Key = $"branch-{b.Id}",
            Name = UiText.T("مهام فرع {0}", UiLanguage.Pick(b.Name, b.NameEn)),
            Icon = "store"
        }));

        var key = boards.Any(b => b.Key == boardKey) ? boardKey! : "mine";

        IQueryable<WorkTask> q = _context.WorkTasks.AsNoTracking().Where(t => t.IsArchived == archived);
        if (key == "mine")
            q = q.Where(t => t.AssignedToUserId == me);
        else if (key == "sent")
            q = q.Where(t => t.CreatedByUserId == me && t.AssignedToUserId != me);
        else if (key == "team")
            q = q.Where(t => memberIds.Contains(t.AssignedToUserId));
        else
        {
            var branchId = int.Parse(key["branch-".Length..], CultureInfo.InvariantCulture);
            q = q.Where(t => t.BranchId == branchId
                             && (t.AssignedToUserId == me || t.CreatedByUserId == me || memberIds.Contains(t.AssignedToUserId)));
        }

        var copies = await q.Select(t => new CopyRow(t.Id, t.BatchId, t.Title, t.Description, t.Status, t.Position, t.CreatedAt,
                t.DueDate, t.CompletedAt, t.AssignedToUserId, t.CreatedByUserId, t.BranchId,
                t.Branch != null ? (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name) : null,
                t.Target, t.Priority, t.SourceAuditAnswerId != null, t.CoverAttachmentId, t.IsArchived, t.ColumnId))
            .ToListAsync();

        // «مهامي»: every copy is its own card. Elsewhere: one card per batch.
        var groups = key == "mine"
            ? copies.Select(c => new List<CopyRow> { c }).ToList()
            : copies.GroupBy(c => c.BatchId?.ToString() ?? $"task-{c.Id}").Select(g => g.OrderBy(c => c.Id).ToList()).ToList();

        var cards = await BuildCardsAsync(groups, user, key == "mine", includeBatchProgress: key != "mine");

        var vm = new TaskBoardViewModel
        {
            BoardKey = key,
            BoardName = boards.First(b => b.Key == key).Name,
            Boards = boards,
            ShowArchived = archived,
            CanAssignOthers = user.ManagedDepartmentId.HasValue,
            Others = await _myWork.CountByTypeAsync(user),
            Labels = await AvailableLabelsAsync(user),
            Assignees = await _recipients.AssignableAsync(user)
        };
        if (key == "mine")
        {
            // 2026-10-13: the viewer's own columns; every copy is the viewer's, placed by ITaskColumnService.Resolve.
            var columns = await _columns.EnsureColumnsAsync(me);
            var columnOf = copies.ToDictionary(c => c.Id, c => ITaskColumnService.Resolve(columns, c.ColumnId, c.Status));
            foreach (var column in columns)
            {
                vm.Columns.Add(new TaskBoardColumn
                {
                    Id = column.Id,
                    Key = $"c{column.Id}",
                    Status = column.Kind,
                    Name = ITaskColumnService.DisplayName(column),
                    KindName = ITaskColumnService.KindName(column.Kind),
                    CanDelete = columns.Count(c => c.Kind == column.Kind) > 1,
                    Cards = cards.Where(c => columnOf[c.Id] == column.Id).OrderBy(c => c.Position).ThenBy(c => c.Id).ToList()
                });
            }
        }
        else
        {
            foreach (var status in ITaskBoardService.ColumnOrder)
            {
                vm.Columns.Add(new TaskBoardColumn
                {
                    Key = status.ToString(),
                    Status = status,
                    Name = ITaskBoardService.ColumnName(status),
                    KindName = ITaskColumnService.KindName(status),
                    Cards = cards.Where(c => c.Status == status).OrderBy(c => c.Position).ThenBy(c => c.Id).ToList()
                });
            }
        }
        vm.Members = cards.SelectMany(c => c.Assignees).GroupBy(p => p.Id).Select(g => g.First()).ToList();
        foreach (var label in cards.SelectMany(c => c.Labels).Where(l => l.Id.HasValue))
            if (vm.Labels.All(l => l.Id != label.Id))
                vm.Labels.Add(new TaskLabelOption { Id = label.Id!.Value, Name = label.Text, ColorKey = label.ColorKey });
        return vm;
    }

    private async Task<List<TaskCardViewModel>> BuildCardsAsync(List<List<CopyRow>> groups, ApplicationUser viewer, bool myBoard, bool includeBatchProgress)
    {
        var today = AppClock.Today;
        var reps = groups.Select(g => g[0]).ToList();
        var batchIds = reps.Where(r => r.BatchId.HasValue).Select(r => r.BatchId!.Value).Distinct().ToList();
        var repIds = reps.Select(r => r.Id).ToList();

        var labels = await LabelsByBatchAsync(batchIds);
        var attachments = (await _context.TaskAttachments.AsNoTracking()
                .Where(a => a.IsActive && a.CommentId == null && batchIds.Contains(a.BatchId))
                .Select(a => new { a.Id, a.BatchId, a.ContentType })
                .ToListAsync())
            .GroupBy(a => a.BatchId)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.Id).ToList());
        var comments = await _context.TaskComments.AsNoTracking()
            .Where(c => !c.IsSystem && batchIds.Contains(c.BatchId))
            .GroupBy(c => c.BatchId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        var checklist = await _context.TaskChecklistItems.AsNoTracking()
            .Where(i => i.IsActive && repIds.Contains(i.WorkTaskId))
            .GroupBy(i => i.WorkTaskId)
            .Select(g => new { g.Key, Total = g.Count(), Done = g.Count(i => i.IsDone) })
            .ToDictionaryAsync(x => x.Key, x => (x.Total, x.Done));
        var batchProgress = includeBatchProgress && batchIds.Count > 0
            ? await _context.WorkTasks.AsNoTracking()
                .Where(t => t.BatchId != null && batchIds.Contains(t.BatchId.Value) && !t.IsArchived)
                .GroupBy(t => t.BatchId!.Value)
                .Select(g => new { g.Key, Total = g.Count(), Done = g.Count(t => t.Status == WorkTaskStatus.Done) })
                .ToDictionaryAsync(x => x.Key, x => (x.Total, x.Done))
            : new Dictionary<Guid, (int Total, int Done)>();

        var userIds = groups.SelectMany(g => g.Select(c => c.AssignedToUserId)).Distinct().ToList();
        var names = await _userManager.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);

        var cards = new List<TaskCardViewModel>();
        foreach (var g in groups)
        {
            var rep = g[0];
            var status = g.Count == 1 ? rep.Status
                : g.All(c => c.Status == WorkTaskStatus.Done) ? WorkTaskStatus.Done
                : g.Any(c => c.Status != WorkTaskStatus.Pending) ? WorkTaskStatus.InProgress
                : WorkTaskStatus.Pending;
            var batch = rep.BatchId ?? Guid.Empty;
            var files = attachments.GetValueOrDefault(batch);
            var (total, done) = checklist.GetValueOrDefault(rep.Id);
            var card = new TaskCardViewModel
            {
                Id = rep.Id,
                BatchId = batch,
                Title = rep.Title,
                HasDescription = !string.IsNullOrWhiteSpace(rep.Description),
                DescriptionPreview = rep.Description is { Length: > 0 } d ? (d.Length > 160 ? d[..160] : d) : null,
                Status = status,
                Position = rep.Position,
                CreatedAt = rep.CreatedAt,
                DueDate = rep.DueDate,
                ChecklistDone = done,
                ChecklistTotal = total,
                AttachmentCount = files?.Count ?? 0,
                CommentCount = comments.GetValueOrDefault(batch),
                CoverAttachmentId = CoverOf(rep.CoverAttachmentId, files?.Select(f => (f.Id, f.ContentType))),
                CanDrag = myBoard && rep.AssignedToUserId == viewer.Id && !rep.IsArchived,
                CanEdit = rep.CreatedByUserId == viewer.Id,
                IsAssignee = rep.AssignedToUserId == viewer.Id,
                IsArchived = rep.IsArchived,
                FromAudit = rep.FromAudit,
                Assignees = g.Select(c => c.AssignedToUserId).Distinct()
                    .Select(id => Person(id, names.GetValueOrDefault(id))).ToList()
            };
            (card.DueState, card.DueText) = Due(rep.DueDate, status == WorkTaskStatus.Done, rep.CompletedAt, today);
            card.Labels = SystemLabels(rep.FromAudit, rep.Priority, rep.Target,
                g.Select(c => c.BranchName).Where(n => n != null).Distinct().ToList());
            card.Labels.AddRange(labels.GetValueOrDefault(batch) ?? new List<CardLabel>());
            if (batchProgress.TryGetValue(batch, out var p) && p.Total > 1 && rep.CreatedByUserId == viewer.Id)
            {
                card.BatchTotal = p.Total;
                card.BatchDone = p.Done;
            }
            cards.Add(card);
        }
        return cards;
    }

    public async Task<TaskCardViewModel?> BuildTileAsync(TaskAccess access, ApplicationUser viewer, bool myBoard)
    {
        var single = myBoard && access.IsAssignee;
        IQueryable<WorkTask> q = _context.WorkTasks.AsNoTracking();
        q = single || access.BatchId == Guid.Empty ? q.Where(t => t.Id == access.Task.Id)
            : q.Where(t => t.BatchId == access.BatchId && t.IsArchived == access.Task.IsArchived);
        var copies = await q.OrderBy(t => t.Id)
            .Select(t => new CopyRow(t.Id, t.BatchId, t.Title, t.Description, t.Status, t.Position, t.CreatedAt,
                t.DueDate, t.CompletedAt, t.AssignedToUserId, t.CreatedByUserId, t.BranchId,
                t.Branch != null ? (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name) : null,
                t.Target, t.Priority, t.SourceAuditAnswerId != null, t.CoverAttachmentId, t.IsArchived, t.ColumnId))
            .ToListAsync();
        // The requested copy represents the group.
        copies = copies.OrderBy(c => c.Id == access.Task.Id ? 0 : 1).ThenBy(c => c.Id).ToList();
        if (copies.Count == 0)
            return null;
        return (await BuildCardsAsync(new List<List<CopyRow>> { copies }, viewer, single, includeBatchProgress: !single)).FirstOrDefault();
    }

    private async Task<Dictionary<Guid, List<CardLabel>>> LabelsByBatchAsync(List<Guid> batchIds) =>
        (await _context.WorkTaskLabels.AsNoTracking()
            .Where(l => batchIds.Contains(l.BatchId) && l.TaskLabel.IsActive)
            .OrderBy(l => l.Id)
            .Select(l => new { l.BatchId, l.TaskLabelId, l.TaskLabel.Name, l.TaskLabel.NameEn, l.TaskLabel.ColorKey })
            .ToListAsync())
        .GroupBy(l => l.BatchId)
        .ToDictionary(g => g.Key, g => g.Select(l => new CardLabel
        {
            Id = l.TaskLabelId,
            Text = UiLanguage.Pick(l.Name, l.NameEn),
            ColorKey = l.ColorKey
        }).ToList());

    private static List<CardLabel> SystemLabels(bool fromAudit, WorkTaskPriority priority, WorkTaskTarget target, List<string?> branchNames)
    {
        var list = new List<CardLabel>();
        if (priority == WorkTaskPriority.Urgent)
            list.Add(new CardLabel { Text = UiText.T("عاجل"), ColorKey = TaskLabelColors.Danger, IsSystem = true });
        if (fromAudit)
            list.Add(new CardLabel { Text = UiText.T("من تدقيق"), ColorKey = TaskLabelColors.Accent, IsSystem = true });
        if (target is WorkTaskTarget.Team or WorkTaskTarget.AllBranches)
            list.Add(new CardLabel { Text = UiText.T("للفريق كله"), ColorKey = TaskLabelColors.Gold, IsSystem = true });
        if (branchNames.Count == 1)
            list.Add(new CardLabel { Text = UiText.T("فرع {0}", branchNames[0]!), ColorKey = TaskLabelColors.Navy, IsSystem = true });
        return list;
    }

    /// <summary>The chosen cover if it is still an active image of the batch, else the first image (HEIC excluded —
    /// browsers can't show it).</summary>
    private static int? CoverOf(int? chosen, IEnumerable<(int Id, string ContentType)>? files)
    {
        var images = files?.Where(f => f.ContentType.StartsWith("image/") && f.ContentType != "image/heic").ToList();
        if (images is null || images.Count == 0)
            return null;
        return chosen is int c && images.Any(i => i.Id == c) ? c : images[0].Id;
    }

    private static (string? State, string? Text) Due(DateOnly? due, bool isDone, DateTime? completedAt, DateOnly today)
    {
        if (isDone)
        {
            var date = due ?? (completedAt.HasValue ? DateOnly.FromDateTime(AppClock.ToBusinessTime(completedAt.Value)) : (DateOnly?)null);
            return date is null ? (null, null) : ("done", DateText(date.Value, today));
        }
        if (due is not DateOnly d)
            return (null, null);
        var state = d < today ? "overdue" : d <= today.AddDays(1) ? "soon" : "later";
        return (state, DateText(d, today));
    }

    public static string DateText(DateOnly date, DateOnly today) =>
        date == today ? UiText.T("النهارده")
        : date == today.AddDays(1) ? UiText.T("بكرة")
        : date == today.AddDays(-1) ? UiText.T("أمس")
        : date.ToString(UiLanguage.IsEnglish ? "MMM d" : "d MMMM", QmDashboardFormat.DisplayCulture);

    private static CardPerson Person(string id, string? name) =>
        new() { Id = id, Name = name ?? UiText.T("غير معروف"), Initials = ITaskBoardService.Initials(name) };

    // ---------------- details ----------------

    public async Task<TaskDetailsViewModel> BuildDetailsAsync(TaskAccess access, ApplicationUser viewer)
    {
        var task = access.Task;
        var userId = viewer.Id;
        var today = AppClock.Today;
        var isDone = task.Status == WorkTaskStatus.Done;
        var editable = !task.IsArchived;
        var assignee = await _userManager.FindByIdAsync(task.AssignedToUserId);
        var creator = await _userManager.FindByIdAsync(task.CreatedByUserId);

        var vm = new TaskDetailsViewModel
        {
            Id = task.Id,
            BatchId = access.BatchId,
            Title = task.Title,
            Description = task.Description,
            AssignedToName = assignee?.FullName ?? UiText.T("غير معروف"),
            CreatedByName = creator?.FullName ?? UiText.T("غير معروف"),
            DueDate = task.DueDate,
            CreatedAt = task.CreatedAt,
            CompletedAt = task.CompletedAt,
            IsDone = isDone,
            IsOverdue = !isDone && task.DueDate.HasValue && task.DueDate.Value < today,
            CanComplete = !isDone && access.IsAssignee && editable,
            BranchName = task.Branch is null ? null : UiLanguage.Pick(task.Branch.Name, task.Branch.NameEn),
            TargetLabel = SentTasksQuery.TargetLabel(task.Target),
            ViewerIsCreator = access.IsCreator && !access.IsAssignee,
            Status = task.Status,
            StatusName = ITaskBoardService.ColumnName(task.Status),
            Priority = task.Priority,
            IsArchived = task.IsArchived,
            CanEditBatch = access.IsCreator && editable,
            CanMove = access.IsAssignee && editable,
            IsParticipant = access.IsParticipant,
            IsCreator = access.IsCreator,
            ViewerInitials = ITaskBoardService.Initials(viewer.FullName),
            BoardName = access.IsAssignee ? UiText.T("مهامي")
                : BranchBoardName(task) ?? (access.IsCreator ? UiText.T("أرسلتها") : UiText.T("كل الفريق")),
            DueText = task.DueDate is DateOnly due ? DateText(due, today) : null
        };

        // 2026-10-13: the assignee picks among their own columns (the status follows the column's kind).
        if (access.IsAssignee)
        {
            var columns = await _columns.EnsureColumnsAsync(task.AssignedToUserId);
            var current = ITaskColumnService.Resolve(columns, task.ColumnId, task.Status);
            vm.Columns = columns.Select(c => new KeyValuePair<string, string>($"c{c.Id}", ITaskColumnService.DisplayName(c))).ToList();
            vm.ColumnKey = $"c{current}";
            vm.StatusName = ITaskColumnService.DisplayName(columns.First(c => c.Id == current));
        }

        // The creator of a multi-recipient task sees every copy and who has done it (2026-09-26).
        var copies = access.BatchId == Guid.Empty
            ? new List<(int Id, string AssignedToUserId, string? BranchName, WorkTaskStatus Status, DateTime? CompletedAt)>()
            : (await _context.WorkTasks.AsNoTracking()
                .Where(t => t.BatchId == access.BatchId && t.IsArchived == task.IsArchived)   // people taken off the task (archived copies) don't count
                .Select(t => new { t.Id, t.AssignedToUserId, BranchName = t.Branch != null ? (UiLanguage.IsEnglish && t.Branch.NameEn != null ? t.Branch.NameEn : t.Branch.Name) : null, t.Status, t.CompletedAt })
                .ToListAsync())
                .Select(c => (c.Id, c.AssignedToUserId, c.BranchName, c.Status, c.CompletedAt)).ToList();
        var copyUserIds = copies.Select(c => c.AssignedToUserId).Append(task.AssignedToUserId).Distinct().ToList();
        var names = await _userManager.Users.Where(u => copyUserIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        if (access.IsCreator && copies.Count > 1)
        {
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
            vm.Assignees = copies.Select(c => c.AssignedToUserId).Distinct().Select(id => Person(id, names.GetValueOrDefault(id))).ToList();
        }
        else
        {
            vm.Assignees = new List<CardPerson> { Person(task.AssignedToUserId, assignee?.FullName) };
        }
        // 2026-10-12: one or several people, on a «شخص» task only (team / branch batches keep their recipients).
        vm.CanChangeAssignee = vm.CanEditBatch && task.Target == WorkTaskTarget.Person && viewer.ManagedDepartmentId.HasValue;

        // Labels: derived + the batch's own.
        vm.Labels = SystemLabels(task.SourceAuditAnswerId.HasValue, task.Priority, task.Target,
            vm.BranchName is null ? new List<string?>() : new List<string?> { vm.BranchName });
        if (access.BatchId != Guid.Empty)
            vm.Labels.AddRange((await LabelsByBatchAsync(new List<Guid> { access.BatchId })).GetValueOrDefault(access.BatchId) ?? new List<CardLabel>());

        // Source audit («من تدقيق 9 أكتوبر»).
        if (task.SourceAuditAnswerId is int answerId)
        {
            var source = await _context.AuditAnswers.AsNoTracking().Where(a => a.Id == answerId)
                .Select(a => new { a.AuditId, a.Audit.VisitDate }).FirstOrDefaultAsync();
            if (source is not null)
            {
                vm.SourceAuditId = source.AuditId;
                vm.SourceAuditText = UiText.T("من تدقيق {0}", DateText(DateOnly.FromDateTime(source.VisitDate), today));
            }
        }

        // Checklist of THIS copy.
        var items = await _context.TaskChecklistItems.AsNoTracking()
            .Where(i => i.WorkTaskId == task.Id && i.IsActive)
            .OrderBy(i => i.Order).ThenBy(i => i.Id)
            .ToListAsync();
        var itemUserIds = items.Where(i => i.AssignedToUserId != null).Select(i => i.AssignedToUserId!).Distinct().ToList();
        var itemNames = await _userManager.Users.Where(u => itemUserIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        vm.Checklist = items.Select(i => new TaskChecklistItemViewModel
        {
            Id = i.Id,
            Text = i.Text,
            IsDone = i.IsDone,
            Assignee = i.AssignedToUserId is null ? null : Person(i.AssignedToUserId, itemNames.GetValueOrDefault(i.AssignedToUserId)),
            CanEdit = access.IsParticipant && editable && (access.IsCreator || i.CreatedByUserId == userId)
        }).ToList();

        // Card attachments (comment files are shown in their comment).
        if (access.BatchId != Guid.Empty)
        {
            var files = await _context.TaskAttachments.AsNoTracking()
                .Where(a => a.BatchId == access.BatchId && a.IsActive && a.CommentId == null)
                .OrderBy(a => a.Id)
                .ToListAsync();
            vm.Attachments = files.Select(a => ToAttachmentViewModel(a, access.IsParticipant && editable && (access.IsCreator || a.UploadedByUserId == userId))).ToList();
            vm.CoverAttachmentId = CoverOf(task.CoverAttachmentId, files.Select(f => (f.Id, f.ContentType)));
        }

        // The shared conversation — participants only (read-only viewers never joined it, same as before).
        if (access.IsParticipant && access.BatchId != Guid.Empty)
        {
            vm.ParticipantCount = (await _conversations.GetParticipantsAsync(access.BatchId)).Count;
            vm.Comments = await _conversations.GetThreadAsync(access.BatchId, userId);
        }
        return vm;
    }

    private static string? BranchBoardName(WorkTask task) =>
        task.Branch is null ? null : UiText.T("مهام فرع {0}", UiLanguage.Pick(task.Branch.Name, task.Branch.NameEn));

    public static TaskAttachmentViewModel ToAttachmentViewModel(TaskAttachment a, bool canRemove) => new()
    {
        Id = a.Id,
        FileName = a.FileName,
        IsImage = a.ContentType.StartsWith("image/") && a.ContentType != "image/heic",
        Kind = ITaskAttachmentService.KindOf(a.FileName),
        SizeText = ITaskAttachmentService.SizeText(a.SizeBytes),
        CommentId = a.CommentId,
        CanRemove = canRemove
    };

    // ---------------- order ----------------

    public async Task PlaceAsync(WorkTask task, int? columnId, WorkTaskStatus status, int? beforeId, int? afterId)
    {
        // The column the card lands in (2026-10-13: the assignee's own column of that status): the assignee's other
        // non-archived cards that show in it, tracked (renumbering).
        var columns = await _columns.EnsureColumnsAsync(task.AssignedToUserId);
        var target = ITaskColumnService.Resolve(columns, columnId, status);
        task.ColumnId = target;
        var column = (await _context.WorkTasks
                .Where(t => t.AssignedToUserId == task.AssignedToUserId && t.Status == status && !t.IsArchived && t.Id != task.Id)
                .OrderBy(t => t.Position).ThenBy(t => t.Id)
                .ToListAsync())
            .Where(t => ITaskColumnService.Resolve(columns, t.ColumnId, t.Status) == target)
            .ToList();

        // The slot: right under the card above (beforeId), else right over the card below (afterId), else the bottom.
        var insertAt = beforeId is int b && column.FindIndex(t => t.Id == b) is var i && i >= 0 ? i + 1
            : afterId is int a && column.FindIndex(t => t.Id == a) is var j && j >= 0 ? j
            : column.Count;
        var prev = insertAt > 0 ? column[insertAt - 1] : null;
        var next = insertAt < column.Count ? column[insertAt] : null;

        var position = prev is not null && next is not null ? (prev.Position + next.Position) / 2
            : prev is not null ? prev.Position + Gap
            : next is not null ? next.Position - Gap
            : Gap;
        var tight = (prev is not null && position - prev.Position < MinGap)
                    || (next is not null && next.Position - position < MinGap);
        if (!tight)
        {
            task.Position = position;
            return;
        }

        // Renumber the whole column 1000, 2000… with the card in its slot.
        column.Insert(insertAt, task);
        for (var k = 0; k < column.Count; k++)
            column[k].Position = (k + 1) * Gap;
    }

    public async Task<double> BottomPositionAsync(string assigneeId, WorkTaskStatus status)
    {
        var max = await _context.WorkTasks
            .Where(t => t.AssignedToUserId == assigneeId && t.Status == status && !t.IsArchived)
            .MaxAsync(t => (double?)t.Position);
        return (max ?? 0) + Gap;
    }

    public async Task<object> CountsAsync(string userId)
    {
        var today = AppClock.Today;
        var rows = await _context.WorkTasks.AsNoTracking()
            .Where(t => t.AssignedToUserId == userId && !t.IsArchived)
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Overdue = g.Count(t => t.DueDate != null && t.DueDate < today) })
            .ToListAsync();
        int Count(WorkTaskStatus s) => rows.FirstOrDefault(r => r.Status == s)?.Count ?? 0;
        return new
        {
            pending = Count(WorkTaskStatus.Pending),
            inProgress = Count(WorkTaskStatus.InProgress),
            done = Count(WorkTaskStatus.Done),
            open = Count(WorkTaskStatus.Pending) + Count(WorkTaskStatus.InProgress),
            overdue = rows.Where(r => r.Status != WorkTaskStatus.Done).Sum(r => r.Overdue)
        };
    }

    // ---------------- labels ----------------

    public async Task<List<TaskLabelOption>> AvailableLabelsAsync(ApplicationUser user)
    {
        var deps = new[] { user.DepartmentId, user.ManagedDepartmentId }.Where(d => d.HasValue).Select(d => d!.Value).ToList();
        return (await _context.TaskLabels.AsNoTracking()
                .Where(l => l.IsActive && (l.DepartmentId == null || deps.Contains(l.DepartmentId.Value)))
                .OrderBy(l => l.Name)
                .Select(l => new { l.Id, l.Name, l.NameEn, l.ColorKey })
                .ToListAsync())
            .Select(l => new TaskLabelOption { Id = l.Id, Name = UiLanguage.Pick(l.Name, l.NameEn), ColorKey = l.ColorKey })
            .ToList();
    }
}
