using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Application.Tasks;

/// <summary>
/// 2026-10-12 (Trello board): the ONE definition of an "open" task copy — not Done and not archived. Pending and
/// InProgress are both open. «مهامي», badges, counts and escalation use this (or the same inline predicate where
/// the query shape needs it), never `Status == Pending`.
/// </summary>
public static class WorkTaskQueries
{
    public static IQueryable<WorkTask> OpenTasks(this IQueryable<WorkTask> tasks) =>
        tasks.Where(t => t.Status != WorkTaskStatus.Done && !t.IsArchived);

    public static bool IsOpen(this WorkTask task) => task.Status != WorkTaskStatus.Done && !task.IsArchived;
}
