using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Localization;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

/// <summary>The outcome of a column change: <see cref="Status"/> 200 = done, otherwise the HTTP status + the message.</summary>
public sealed record TaskColumnResult(int Status, string? Error, TaskColumn? Column = null)
{
    public static TaskColumnResult Ok(TaskColumn? column = null) => new(200, null, column);
    public static TaskColumnResult Bad(string error) => new(400, error);
    public static TaskColumnResult NotFound() => new(404, UiText.T("العمود مش موجود."));
}

/// <summary>
/// 2026-10-13 (Trello board phase 2a): each user's own «مهامي» columns (TaskColumn). The ONE place that knows them:
///   • Every column has a kind (WorkTaskStatus). A card in it has that status, so every status rule stays as it was.
///   • The three defaults are created lazily (<see cref="EnsureColumnsAsync"/>); at least one active column of every
///     kind always exists — deleting the last one of a kind is impossible (the cards must move to a column of the
///     same kind, and that column has to exist).
///   • A copy's column = <see cref="Resolve"/>: its ColumnId when that is an active column of its status, otherwise
///     the first column of its status. Status changes made anywhere else therefore never strand a card.
///   • Only the owner changes their columns; at most <see cref="MaxColumns"/>; nothing is hard-deleted.
/// </summary>
public interface ITaskColumnService
{
    const int MaxColumns = 10;
    const int MaxNameLength = 60;

    static readonly WorkTaskStatus[] Kinds = { WorkTaskStatus.Pending, WorkTaskStatus.InProgress, WorkTaskStatus.Done };

    /// <summary>The user's active columns in board order; creates any missing default (one per kind).</summary>
    Task<List<TaskColumn>> EnsureColumnsAsync(string userId);

    Task<TaskColumnResult> CreateAsync(string userId, string? name, WorkTaskStatus kind);
    Task<TaskColumnResult> RenameAsync(string userId, int columnId, string? name);

    /// <summary>Puts the column right after <paramref name="beforeId"/> (or right before <paramref name="afterId"/>).</summary>
    Task<TaskColumnResult> MoveAsync(string userId, int columnId, int? beforeId, int? afterId);

    /// <summary>Soft-deletes the column; its cards go to the bottom of <paramref name="moveToId"/> (same kind).</summary>
    Task<TaskColumnResult> DeleteAsync(string userId, int columnId, int? moveToId);

    /// <summary>The column a card shows in (see the class summary). <paramref name="columns"/> = EnsureColumnsAsync's list.</summary>
    static int Resolve(IReadOnlyList<TaskColumn> columns, int? columnId, WorkTaskStatus status)
    {
        if (columnId is int id && columns.FirstOrDefault(c => c.Id == id) is { } own && own.Kind == status)
            return own.Id;
        return columns.First(c => c.Kind == status).Id;
    }

    static string DisplayName(TaskColumn column) => column.Name ?? ITaskBoardService.ColumnName(column.Kind);

    /// <summary>«جديدة» / «جارية» / «منجزة» — the kind as the «نوع العمود» picker names it.</summary>
    static string KindName(WorkTaskStatus kind) => kind switch
    {
        WorkTaskStatus.InProgress => UiText.T("جارية"),
        WorkTaskStatus.Done => UiText.T("منجزة"),
        _ => UiText.T("لم تبدأ")
    };
}

public class TaskColumnService : ITaskColumnService
{
    private const double Gap = 1000d;
    private const double MinGap = 0.001d;

    private readonly IApplicationDbContext _context;

    public TaskColumnService(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<List<TaskColumn>> EnsureColumnsAsync(string userId)
    {
        var columns = await ActiveAsync(userId);
        var missing = ITaskColumnService.Kinds.Where(k => columns.All(c => c.Kind != k)).ToList();
        if (missing.Count == 0)
            return columns;

        var next = columns.Count == 0 ? 0 : columns.Max(c => c.Position);
        var added = missing.Select(kind => new TaskColumn
        {
            UserId = userId,
            Kind = kind,
            Position = next += Gap,
            CreatedBy = userId
        }).ToList();
        _context.TaskColumns.AddRange(added);
        try
        {
            await _context.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            // Two first requests at once: the filtered unique index (UserId, Kind | Name NULL, active) let only one
            // create the defaults — use theirs.
            foreach (var c in added)
                _context.TaskColumns.Entry(c).State = EntityState.Detached;
        }
        return await ActiveAsync(userId);
    }

    public async Task<TaskColumnResult> CreateAsync(string userId, string? name, WorkTaskStatus kind)
    {
        if (!ITaskColumnService.Kinds.Contains(kind))
            return TaskColumnResult.Bad(UiText.T("نوع العمود غير معروف."));
        var error = CheckName(name);
        if (error is not null)
            return TaskColumnResult.Bad(error);
        var columns = await EnsureColumnsAsync(userId);
        if (columns.Count >= ITaskColumnService.MaxColumns)
            return TaskColumnResult.Bad(UiText.T("أقصى عدد {0} أعمدة.", ITaskColumnService.MaxColumns));

        var column = new TaskColumn
        {
            UserId = userId,
            Name = name!.Trim(),
            Kind = kind,
            Position = columns.Max(c => c.Position) + Gap,
            CreatedBy = userId
        };
        _context.TaskColumns.Add(column);
        await _context.SaveChangesAsync(CancellationToken.None);
        return TaskColumnResult.Ok(column);
    }

    public async Task<TaskColumnResult> RenameAsync(string userId, int columnId, string? name)
    {
        var error = CheckName(name);
        if (error is not null)
            return TaskColumnResult.Bad(error);
        var column = await _context.TaskColumns.FirstOrDefaultAsync(c => c.Id == columnId && c.UserId == userId && c.IsActive);
        if (column is null)
            return TaskColumnResult.NotFound();

        column.Name = name!.Trim();
        column.UpdatedAt = DateTime.UtcNow;
        column.UpdatedBy = userId;
        await _context.SaveChangesAsync(CancellationToken.None);
        return TaskColumnResult.Ok(column);
    }

    public async Task<TaskColumnResult> MoveAsync(string userId, int columnId, int? beforeId, int? afterId)
    {
        var columns = await EnsureColumnsAsync(userId);
        var column = columns.FirstOrDefault(c => c.Id == columnId);
        if (column is null)
            return TaskColumnResult.NotFound();

        // Reordering can change which column is the first of its kind (= where cards without their own column show):
        // pin every card to the column it shows in now, so moving a column never moves cards between columns.
        await PinCardsAsync(userId, columns);

        var others = columns.Where(c => c.Id != columnId).ToList();
        var insertAt = beforeId is int b && others.FindIndex(c => c.Id == b) is var i && i >= 0 ? i + 1
            : afterId is int a && others.FindIndex(c => c.Id == a) is var j && j >= 0 ? j
            : others.Count;
        var prev = insertAt > 0 ? others[insertAt - 1] : null;
        var next = insertAt < others.Count ? others[insertAt] : null;
        var position = prev is not null && next is not null ? (prev.Position + next.Position) / 2
            : prev is not null ? prev.Position + Gap
            : next is not null ? next.Position - Gap
            : Gap;
        if ((prev is not null && position - prev.Position < MinGap) || (next is not null && next.Position - position < MinGap))
        {
            others.Insert(insertAt, column);
            for (var k = 0; k < others.Count; k++)
                others[k].Position = (k + 1) * Gap;
        }
        else
        {
            column.Position = position;
        }
        await _context.SaveChangesAsync(CancellationToken.None);
        return TaskColumnResult.Ok(column);
    }

    public async Task<TaskColumnResult> DeleteAsync(string userId, int columnId, int? moveToId)
    {
        var columns = await EnsureColumnsAsync(userId);
        var column = columns.FirstOrDefault(c => c.Id == columnId);
        if (column is null)
            return TaskColumnResult.NotFound();
        var target = columns.FirstOrDefault(c => c.Id == moveToId && c.Id != columnId);
        if (columns.Count(c => c.Kind == column.Kind) < 2)
            return TaskColumnResult.Bad(UiText.T("لازم يفضل عمود واحد على الأقل من نوع «{0}».", ITaskColumnService.KindName(column.Kind)));
        if (target is null || target.Kind != column.Kind)
            return TaskColumnResult.Bad(UiText.T("اختار عمود من نفس النوع تتنقل له المهام."));

        // Every card that shows in this column (its own ColumnId, or the fallback when this is the first column of
        // its kind) goes to the bottom of the target, keeping its order. Archived copies too, so a restore lands right.
        var sameKind = await _context.WorkTasks
            .Where(t => t.AssignedToUserId == userId && t.Status == column.Kind)
            .ToListAsync();
        var cards = sameKind
            .Where(t => ITaskColumnService.Resolve(columns, t.ColumnId, t.Status) == column.Id)
            .OrderBy(t => t.Position).ThenBy(t => t.Id)
            .ToList();
        var bottom = sameKind
            .Where(t => ITaskColumnService.Resolve(columns, t.ColumnId, t.Status) == target.Id)
            .Select(t => (double?)t.Position).Max() ?? 0;
        foreach (var t in cards)
        {
            t.ColumnId = target.Id;
            t.Position = bottom += Gap;
        }

        column.IsActive = false;
        column.UpdatedAt = DateTime.UtcNow;
        column.UpdatedBy = userId;
        await _context.SaveChangesAsync(CancellationToken.None);
        return TaskColumnResult.Ok(target);
    }

    private async Task PinCardsAsync(string userId, IReadOnlyList<TaskColumn> columns)
    {
        var cards = await _context.WorkTasks.Where(t => t.AssignedToUserId == userId).ToListAsync();
        foreach (var t in cards)
        {
            var shown = ITaskColumnService.Resolve(columns, t.ColumnId, t.Status);
            if (t.ColumnId != shown)
                t.ColumnId = shown;
        }
    }

    private Task<List<TaskColumn>> ActiveAsync(string userId) =>
        _context.TaskColumns
            .Where(c => c.UserId == userId && c.IsActive)
            .OrderBy(c => c.Position).ThenBy(c => c.Id)
            .ToListAsync();

    private static string? CheckName(string? name)
    {
        var text = name?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return UiText.T("اكتب اسم العمود.");
        if (text.Length > ITaskColumnService.MaxNameLength)
            return UiText.T("اسم العمود طويل جدًا (الحد الأقصى {0} حرف).", ITaskColumnService.MaxNameLength);
        return null;
    }
}
